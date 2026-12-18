using UnityEngine;
using UnityEngine.InputSystem;

public enum PlayerState { Grounded, Airborne, Ledge, Climbing }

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
    [SerializeField] private LayerMask groundMask = ~0;   // todo menos la capa Player
    [SerializeField] private float groundCheckDistance = 0.05f;
    [SerializeField] private float maxFallSpeed = -30f;

    [Header("Cornisa - agarre")]
    [Tooltip("Hijo DIRECTO del personaje (no de un hueso), entre las manos con Hanging Idle")]
    [SerializeField] private Transform gripPoint;
    [SerializeField] private float hangDistance = 0.2f;
    [SerializeField] private float grabCooldown = 0.3f;
    [SerializeField] private float grabBlendTime = 0.15f;
    [SerializeField] private float shimmySpeed = 0.8f;
    [SerializeField] private float shimmyYOffset = 0f;

    [Header("Cornisa - sensor")]
    [SerializeField] private float sensorRadius = 0.4f;
    [SerializeField] private float sensorForward = 0.2f;
    [SerializeField] private LayerMask ledgeMask = ~0;
    [SerializeField] private float maxHandsAboveEdge = 0.25f;
    [SerializeField] private float maxHandsBelowEdge = 0.9f;
    [SerializeField] private float maxGrabDistance = 1.5f;

    [Header("Cornisa - subir")]
    [SerializeField] private float climbDuration = 1.8f;
    [SerializeField] private float verticalPhase = 0.65f;
    [SerializeField] private float topInset = 0.4f;   // cuanto se adentra sobre la cornisa al subir

    // --- Cornisa ---
    private Ledge currentLedge;
    private Ledge ignoredLedge;      // la cornisa de la que te acabas de soltar: no se reagarra hasta aterrizar
    private float ledgeT;
    private float nextGrabTime;
    private Vector3 localGripOffset;
    private float grabBlend = 1f;
    private Vector3 grabStartPos;
    private Quaternion grabStartRot;
    private float shimmyAmount;
    private readonly Collider[] hits = new Collider[8];

    // --- Subida ---
    private float climbTimer;
    private Vector3 climbStart, climbEnd;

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

    // Lectura para otros scripts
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
        localGripOffset = transform.InverseTransformPoint(gripPoint.position);
    }

    private void Update()
    {
        // Estados que NO usan locomoción: salen antes de UpdateGroundState,
        // que es quien reescribe 'state' en cada frame.
        if (state == PlayerState.Ledge) { UpdateLedge(); return; }
        if (state == PlayerState.Climbing) { UpdateClimb(); return; }

        // Red de seguridad: en locomoción el controller siempre debe estar activo
        if (!controller.enabled) controller.enabled = true;

        UpdateGroundState();
        if (groundedNow) ignoredLedge = null;

        if (state == PlayerState.Airborne && verticalVelocity <= 1f && Time.time >= nextGrabTime)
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

    // ---------- Detección de cornisa ----------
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
            if (l == null || l == ignoredLedge) continue;
            float d = Vector3.Distance(l.ClosestPoint(gripPoint.position), gripPoint.position);
            if (d < bestDist) { bestDist = d; best = l; }
        }
        return best;
    }

    private bool CanGrab(Ledge ledge)
    {
        Vector3 edge = ledge.ClosestPoint(gripPoint.position);

        float handsToEdge = edge.y - gripPoint.position.y;   // positivo = manos por debajo
        if (handsToEdge < -maxHandsAboveEdge || handsToEdge > maxHandsBelowEdge) return false;

        Vector3 toPlayer = transform.position - edge;
        if (Vector3.Dot(toPlayer, ledge.Normal) < 0f) return false;

        Vector3 flat = Vector3.ProjectOnPlane(toPlayer, Vector3.up);
        return flat.magnitude < maxGrabDistance;
    }

    // ---------- Cornisa: agarrar, moverse, soltarse ----------
    private void GrabLedge(Ledge ledge)
    {
        currentLedge = ledge;
        state = PlayerState.Ledge;
        verticalVelocity = 0f;
        horizontalVelocity = Vector3.zero;
        jumpHeld = false;
        ledgeT = ledge.GetT(gripPoint.position);

        controller.enabled = false;

        grabStartPos = transform.position;
        grabStartRot = transform.rotation;
        grabBlend = 0f;
        shimmyAmount = 0f;

        // Limpia cualquier resto de un intento anterior
        animator.ResetTrigger("Jump");
        animator.ResetTrigger("ClimbUp");
        animator.SetBool("Climbing", false);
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

        // D = derecha del personaje, sea cual sea la orientación del eje de la cornisa
        float side = Mathf.Sign(Vector3.Dot(transform.right, currentLedge.Axis));
        float dir = h * side;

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

    public void ReleaseLedge()
    {
        if (state != PlayerState.Ledge) return;

        ignoredLedge = currentLedge;     // no te reagarras a ella hasta aterrizar
        currentLedge = null;

        controller.enabled = true;
        animator.SetBool("Hanging", false);
        animator.SetBool("Climbing", false);
        animator.SetFloat("Shimmy", 0f);

        nextGrabTime = Time.time + grabCooldown;
        verticalVelocity = -1f;
        groundedTimer = 0f;
        grabBlend = 1f;
        state = PlayerState.Airborne;
    }

    // ---------- Cornisa: subir ----------
    private void TryClimb()
    {
        if (currentLedge == null || currentLedge.topPoint == null) return;

        // Destino: sobre el punto de la cornisa donde estás, adentrado topInset, a la altura de TopPoint
        Vector3 top = currentLedge.PointAt(ledgeT) - currentLedge.Normal * topInset;
        top.y = currentLedge.topPoint.position.y;

        // ¿Hay espacio para la cápsula?
        Vector3 a = top + Vector3.up * (controller.radius + 0.1f);
        Vector3 b = top + Vector3.up * (controller.height - controller.radius);
        if (Physics.CheckCapsule(a, b, controller.radius * 0.9f, groundMask, QueryTriggerInteraction.Ignore))
            return;

        climbStart = transform.position;
        climbEnd = top;
        climbTimer = 0f;
        state = PlayerState.Climbing;

        animator.SetBool("Climbing", true);
        animator.SetTrigger("ClimbUp");
    }

    private void UpdateClimb()
    {
        climbTimer += Time.deltaTime;
        float t = Mathf.Clamp01(climbTimer / climbDuration);

        // Primero sube en vertical, luego avanza sobre la cornisa
        Vector3 mid = new Vector3(climbStart.x, climbEnd.y, climbStart.z);
        Vector3 pos;
        if (t < verticalPhase)
            pos = Vector3.Lerp(climbStart, mid, Mathf.SmoothStep(0f, 1f, t / verticalPhase));
        else
            pos = Vector3.Lerp(mid, climbEnd, Mathf.SmoothStep(0f, 1f, (t - verticalPhase) / (1f - verticalPhase)));

        transform.position = pos;

        if (t >= 1f) FinishClimb();
    }

    private void FinishClimb()
    {
        transform.position = climbEnd;
        controller.enabled = true;

        animator.SetBool("Hanging", false);
        animator.SetBool("Climbing", false);
        animator.SetBool("Grounded", true);

        ignoredLedge = currentLedge;
        currentLedge = null;
        horizontalVelocity = Vector3.zero;
        verticalVelocity = GroundedStick;
        groundedTimer = coyoteTime;
        nextGrabTime = Time.time + grabCooldown;
        state = PlayerState.Grounded;
    }

    // ---------- Input ----------
    private void OnMove(InputValue value) => moveInput = value.Get<Vector2>();
    private void OnRun(InputValue value) => running = value.isPressed;

    // Acción "Drop" en el Input Actions
    private void OnDrop(InputValue value)
    {
        if (value.isPressed && state == PlayerState.Ledge && grabBlend >= 1f) ReleaseLedge();
    }

    private void OnJump(InputValue value)
    {
        if (value.isPressed)
        {
            if (state == PlayerState.Ledge)
            {
                if (grabBlend >= 1f) TryClimb();
                return;
            }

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

    // ---------- Gizmos ----------
    private void OnDrawGizmosSelected()
    {
        if (gripPoint == null) return;
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(gripPoint.position + transform.forward * sensorForward, sensorRadius);
    }

    private void OnDrawGizmos()
    {
        if (currentLedge == null) return;
        Gizmos.color = Color.green;
        Gizmos.DrawSphere(currentLedge.PointAt(ledgeT), 0.08f);
        Gizmos.color = Color.red;
        Gizmos.DrawSphere(transform.position, 0.08f);
    }
}