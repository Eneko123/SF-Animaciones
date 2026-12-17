using UnityEngine;
using UnityEngine.InputSystem;

public enum PlayerState { Grounded, Airborne, Ledge }

[RequireComponent(typeof(PlayerInput))]
[RequireComponent(typeof(CharacterController))]
public class Player : MonoBehaviour
{
    [Header("Movimiento")]
    [SerializeField] private float walkSpeed = 1.5f;
    [SerializeField] private float runSpeed = 5f;
    [SerializeField] private float acceleration = 12f;
    [SerializeField] private float rotationSpeed = 540f;

    [Header("Salto")]
    [SerializeField] private float minJumpHeight = 0.6f;
    [SerializeField] private float maxHoldTime = 0.25f;        // tiempo máximo que el botón alarga el salto
    [SerializeField] private float heldGravityMultiplier = 0.35f;
    [SerializeField] private float coyoteTime = 0.1f;

    [Header("Suelo")]
    [SerializeField] private LayerMask groundMask = ~0;   // todo menos la capa Player
    [SerializeField] private float groundCheckDistance = 0.1f;
    [SerializeField] private float maxFallSpeed = -30f;

    [Header("Cornisa")]
    [SerializeField] private float hangDistance = 0.3f;  // distancia del cuerpo a la pared
    [SerializeField] private float hangDepth = 1.7f;     // de las manos a los pies, ajústalo a ojo
    [SerializeField] private float grabCooldown = 0.3f;
    private Ledge nearbyLedge;
    private Ledge currentLedge;
    private float ledgeT;
    private float nextGrabTime;

    private bool groundedNow;
    private const float Gravity = -9.8f;
    private const float GroundedStick = -2f;

    private CharacterController controller;
    private Animator animator;

    private PlayerState state;
    private Vector2 moveInput;
    private bool running;
    private bool canPlayerMove = true;

    private Vector3 horizontalVelocity;
    private float verticalVelocity;

    private float groundedTimer;
    private bool jumpHeld;
    private float holdTimer;

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        animator = GetComponent<Animator>();
    }

    private void Update()
    {
        if (state == PlayerState.Ledge) { UpdateLedge(); return; }  // nada de gravedad ni locomoción

        UpdateGroundState();

        if (state == PlayerState.Airborne && verticalVelocity <= 0f
            && nearbyLedge != null && Time.time >= nextGrabTime)
        {
            GrabLedge(nearbyLedge);
            return;
        }

        ApplyGravity();
        ApplyGravity();
        ApplyHorizontalMovement();

        Vector3 move = horizontalVelocity + Vector3.up * verticalVelocity;
        controller.Move(move * Time.deltaTime);

        UpdateAnimator();
    }

    private void OnTriggerEnter(Collider other)
    {
        Ledge l = other.GetComponentInParent<Ledge>();
        if (l != null) nearbyLedge = l;
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.GetComponentInParent<Ledge>() == nearbyLedge) nearbyLedge = null;
    }

    private bool CheckGround()
    {
        // Centro de la esfera inferior de la cápsula
        Vector3 bottom = transform.position + controller.center
                       + Vector3.down * (controller.height * 0.5f - controller.radius);
        return Physics.CheckSphere(
            bottom + Vector3.down * groundCheckDistance,
            controller.radius * 0.95f,
            groundMask,
            QueryTriggerInteraction.Ignore);
    }

    private void UpdateGroundState()
    {
        // Si estamos subiendo (salto) nunca cuenta como suelo
        groundedNow = CheckGround() && verticalVelocity <= 0.01f;

        if (groundedNow) groundedTimer = coyoteTime;
        else groundedTimer -= Time.deltaTime;

        state = groundedTimer > 0f ? PlayerState.Grounded : PlayerState.Airborne;
    }

    private void ApplyGravity()
    {
        if (groundedNow)
        {
            verticalVelocity = GroundedStick;
            return;
        }

        float g = Gravity;
        if (jumpHeld && verticalVelocity > 0f && holdTimer < maxHoldTime)
        {
            g *= heldGravityMultiplier;
            holdTimer += Time.deltaTime;
        }
        verticalVelocity = Mathf.Max(verticalVelocity + g * Time.deltaTime, maxFallSpeed);
    }

    private void UpdateAnimator()
    {
        Vector3 v = controller.velocity;
        v.y = 0f;
        animator.SetFloat("Speed", v.magnitude, 0.1f, Time.deltaTime);
        animator.SetBool("Grounded", groundedNow);
        animator.SetFloat("VerticalVel", verticalVelocity);
    }

    private void ApplyHorizontalMovement()
    {
        Vector3 dir = Vector3.zero;
        if (canPlayerMove && moveInput.sqrMagnitude > 0.01f)
        {
            Transform cam = Camera.main != null ? Camera.main.transform : transform;
            Vector3 fwd = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
            Vector3 right = Vector3.ProjectOnPlane(cam.right, Vector3.up).normalized;
            dir = (right * moveInput.x + fwd * moveInput.y).normalized;
        }

        float targetSpeed = running ? runSpeed : walkSpeed;
        Vector3 targetVelocity = dir * targetSpeed;
        horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, targetVelocity, acceleration * Time.deltaTime);

        if (dir != Vector3.zero)
        {
            Quaternion targetRot = Quaternion.LookRotation(dir);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, rotationSpeed * Time.deltaTime);
        }
    }

    private void GrabLedge(Ledge ledge)
    {
        currentLedge = ledge;
        state = PlayerState.Ledge;
        verticalVelocity = 0f;
        horizontalVelocity = Vector3.zero;
        ledgeT = ledge.GetT(transform.position);

        PlaceOnLedge();
        animator.SetBool("Hanging", true);
    }

    private void PlaceOnLedge()
    {
        Vector3 pos = currentLedge.PointAt(ledgeT)
                    + currentLedge.Normal * hangDistance
                    + Vector3.down * hangDepth;

        controller.enabled = false;           // para poder teletransportar
        transform.position = pos;
        transform.rotation = Quaternion.LookRotation(-currentLedge.Normal);
        controller.enabled = true;
    }

    private void UpdateLedge() { /* shimmy, subir y soltarse: pasos siguientes */ }

    // ---- Input ----
    private void OnMove(InputValue value) => moveInput = value.Get<Vector2>();
    private void OnRun(InputValue value) => running = value.isPressed;

    private void OnJump(InputValue value)
    {
        if (value.isPressed)
        {
            if (!canPlayerMove || state != PlayerState.Grounded) return;

            verticalVelocity = Mathf.Sqrt(minJumpHeight * -2f * Gravity);
            groundedTimer = 0f;
            groundedNow = false;
            jumpHeld = true;
            holdTimer = 0f;
            animator.SetTrigger("Jump");
        }
        else
        {
            jumpHeld = false;
        }
    }

    public PlayerState GetState() => state;
    public void SetCanPlayerMove(bool value) => canPlayerMove = value;
}