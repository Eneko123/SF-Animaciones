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
    [SerializeField] private float maxHoldTime = 0.25f;
    [SerializeField] private float heldGravityMultiplier = 0.35f;
    [SerializeField] private float coyoteTime = 0.1f;

    [Header("Suelo")]
    [SerializeField] private LayerMask groundMask = ~0;
    [SerializeField] private float groundCheckDistance = 0.05f;
    [SerializeField] private float maxFallSpeed = -30f;

    [Header("Cornisa")]
    [Tooltip("Hijo DIRECTO del personaje (no de un hueso), colocado entre las manos con Hanging Idle")]
    [SerializeField] private Transform gripPoint;
    [SerializeField] private float hangDistance = 0.2f;
    [SerializeField] private float grabCooldown = 0.3f;
    [SerializeField] private float shimmySpeed = 0.8f;
    [SerializeField] private float grabBlendTime = 0.15f;

    [Header("Sensor de cornisa")]
    [SerializeField] private float sensorRadius = 0.4f;
    [SerializeField] private float sensorForward = 0.2f;
    [SerializeField] private LayerMask ledgeMask = ~0;
    private readonly Collider[] hits = new Collider[8];

    [Header("Condiciones de agarre")]
    [SerializeField] private float maxHandsAboveEdge = 0.1f;   // cuanto pueden estar las manos POR ENCIMA del borde
    [SerializeField] private float maxHandsBelowEdge = 0.6f;   // cuanto pueden estar POR DEBAJO
    [SerializeField] private float maxGrabDistance = 1f;       // distancia horizontal a la pared

    [Header("Parche shimmy (poner a 0 si usas IK)")]
    [SerializeField] private float shimmyYOffset = 0f;

    // --- Cornisa ---
    private Ledge nearbyLedge;
    private Ledge currentLedge;
    private float ledgeT;
    private float nextGrabTime;
    private Vector3 localGripOffset;
    private float grabBlend = 1f;
    private Vector3 grabStartPos;
    private Quaternion grabStartRot;
    private float shimmyAmount;

    // --- Estado general ---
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

    // Lectura para otros scripts (IK de manos, etc.)
    public bool IsOnLedge => state == PlayerState.Ledge;
    public bool LedgeReady => state == PlayerState.Ledge && grabBlend >= 1f;
    public Ledge CurrentLedge => currentLedge;
    public float LedgeT => ledgeT;
    public PlayerState GetState() => state;
    public void SetCanPlayerMove(bool value) => canPlayerMove = value;

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        animator = GetComponentInChildren<Animator>();

        // Offset del punto de agarre, calculado UNA vez en espacio local
        localGripOffset = transform.InverseTransformPoint(gripPoint.position);
    }

    private void Update()
    {
        if (state == PlayerState.Ledge) { UpdateLedge(); return; }

        UpdateGroundState();

        if (state == PlayerState.Airborne && verticalVelocity <= 0f && Time.time >= nextGrabTime)
        {
            Ledge candidate = FindLedge();
            if (candidate != null && CanGrab(candidate))
            {
                GrabLedge(candidate);
                return;
            }
        }

        ApplyGravity();
        ApplyHorizontalMovement();

        Vector3 move = horizontalVelocity + Vector3.up * verticalVelocity;
        controller.Move(move * Time.deltaTime);

        UpdateAnimator();
    }

    // ---------- Suelo ----------
    private bool CheckGround()
    {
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

    // ---------- Cornisa ----------
    private Ledge FindLedge()
    {
        Vector3 center = gripPoint.position + transform.forward * sensorForward;
        int n = Physics.OverlapSphereNonAlloc(center, sensorRadius, hits,
                                              ledgeMask, QueryTriggerInteraction.Collide);
        Ledge best = null;
        float bestDist = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            Ledge l = hits[i].GetComponentInParent<Ledge>();
            if (l == null) continue;
            float d = Vector3.Distance(l.ClosestPoint(gripPoint.position), gripPoint.position);
            if (d < bestDist) { bestDist = d; best = l; }
        }
        return best;
    }

    private bool CanGrab(Ledge ledge)
    {
        Vector3 edge = ledge.ClosestPoint(gripPoint.position);

        // 1. Las manos no pueden estar por encima del borde (evita agarrarse estando encima)
        float handsToEdge = edge.y - gripPoint.position.y;   // positivo = manos por debajo
        if (handsToEdge < -maxHandsAboveEdge || handsToEdge > maxHandsBelowEdge) return false;

        // 2. Debes estar en el lado de la normal
        Vector3 toPlayer = transform.position - edge;
        if (Vector3.Dot(toPlayer, ledge.Normal) < 0f) return false;

        // 3. Cerca de la pared en horizontal
        Vector3 flat = Vector3.ProjectOnPlane(toPlayer, Vector3.up);
        return flat.magnitude < maxGrabDistance;
    }

    private void GrabLedge(Ledge ledge)
    {
        currentLedge = ledge;
        state = PlayerState.Ledge;
        verticalVelocity = 0f;
        horizontalVelocity = Vector3.zero;
        jumpHeld = false;
        ledgeT = ledge.GetT(gripPoint.position);

        // El CharacterController se apaga UNA vez mientras cuelgas
        controller.enabled = false;

        // Empieza la mezcla suave desde donde estamos
        grabStartPos = transform.position;
        grabStartRot = transform.rotation;
        grabBlend = 0f;
        shimmyAmount = 0f;

        animator.ResetTrigger("Jump");
        animator.SetBool("Grounded", false);
        animator.SetFloat("Shimmy", 0f);
        animator.SetBool("Hanging", true);
    }

    private void ComputeLedgePose(out Vector3 pos, out Quaternion rot)
    {
        rot = Quaternion.LookRotation(-currentLedge.Normal);
        Vector3 target = currentLedge.PointAt(ledgeT) + currentLedge.Normal * hangDistance;
        pos = target - rot * localGripOffset + Vector3.down * (shimmyYOffset * shimmyAmount);
    }

    private void UpdateLedge()
    {
        bool blending = grabBlend < 1f;
        float h = (canPlayerMove && !blending) ? moveInput.x : 0f;

        // Si sale invertido, usa -h
        float dir = h;

        float length = Vector3.Distance(currentLedge.left.position, currentLedge.right.position);
        float newT = Mathf.Clamp01(ledgeT + (dir * shimmySpeed * Time.deltaTime) / length);
        bool atLimit = Mathf.Approximately(newT, ledgeT);
        ledgeT = newT;

        float animValue = atLimit ? 0f : h;
        animator.SetFloat("Shimmy", animValue, 0.1f, Time.deltaTime);
        shimmyAmount = Mathf.MoveTowards(shimmyAmount, Mathf.Abs(animValue), Time.deltaTime * 8f);

        ComputeLedgePose(out Vector3 pos, out Quaternion rot);

        if (blending)
        {
            grabBlend = Mathf.Min(1f, grabBlend + Time.deltaTime / grabBlendTime);
            float s = Mathf.SmoothStep(0f, 1f, grabBlend);
            pos = Vector3.Lerp(grabStartPos, pos, s);
            rot = Quaternion.Slerp(grabStartRot, rot, s);
        }

        transform.SetPositionAndRotation(pos, rot);
    }

    //public void ReleaseLedge()
    //{
    //    if (state != PlayerState.Ledge) return;

    //    controller.enabled = true;
    //    animator.SetBool("Hanging", false);
    //    animator.SetFloat("Shimmy", 0f);

    //    currentLedge = null;
    //    nearbyLedge = null;
    //    nextGrabTime = Time.time + grabCooldown;
    //    verticalVelocity = 0f;
    //    groundedTimer = 0f;
    //    grabBlend = 1f;
    //    state = PlayerState.Airborne;
    //}

    // ---------- Input ----------
    private void OnMove(InputValue value) => moveInput = value.Get<Vector2>();
    private void OnRun(InputValue value) => running = value.isPressed;

    // Crea una acción "Drop" en tu Input Actions para soltarte
    //private void OnDrop(InputValue value)
    //{
    //    if (value.isPressed && state == PlayerState.Ledge && grabBlend >= 1f) ReleaseLedge();
    //}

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

    private void OnDrawGizmos()
    {
        if (currentLedge == null) return;
        Gizmos.color = Color.green;
        Gizmos.DrawSphere(currentLedge.PointAt(ledgeT), 0.08f);
        Gizmos.color = Color.red;
        Gizmos.DrawSphere(transform.position, 0.08f);
        if (gripPoint == null) return;
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(gripPoint.position + transform.forward * sensorForward, sensorRadius);
    }
}