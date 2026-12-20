using UnityEngine;
using UnityEngine.Animations.Rigging;
using UnityEngine.InputSystem;

public enum PlayerState { Grounded, Airborne, Ledge, Climbing, PickUp, Ragdoll }

[RequireComponent(typeof(PlayerInput), typeof(CharacterController))]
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

    [Header("Cornisa - agarre")]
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
    [SerializeField] private float topInset = 0.4f;

    [Header("Tableta")]
    [SerializeField] private Transform handSocket;
    [SerializeField] private Transform backSocket;
    [SerializeField] private LayerMask tabletMask = ~0;
    [SerializeField] private float pickupRadius = 1f;
    [SerializeField] private string upperLayerName = "UpperBody";
    [SerializeField] private string pickupLayerName = "Pickup";
    [SerializeField] private float pickupDuration = 2f;
    [SerializeField] private float grabTime = 0.8f;
    [SerializeField] private float grabReachDistance = 0.15f;
    [SerializeField] private float grabMaxWait = 0.6f;
    [SerializeField] private float postGrabLock = 0.4f;
    [SerializeField] private float highTabletHeight = 1f;
    [SerializeField] private float lowTabletHeight = 0.2f;
    [SerializeField] private float minPickupWeight = 0.25f;
    [SerializeField] private float attachBlendTime = 0.2f;
    [SerializeField] private float readDelay = 0.25f;
    [SerializeField] private float handDelay = 0.1f;
    [SerializeField] private float backDelay = 0.15f;

    [Header("Ragdoll")]
    [SerializeField] private float ragdollFallTime = 1f;

    private const float Gravity = -9.8f;
    private const float GroundedStick = -2f;

    private CharacterController controller;
    private Animator animator;
    private RigBuilder rigBuilder;
    private RagdollController ragdoll;
    private readonly Collider[] hits = new Collider[16];

    private PlayerState state;
    private Vector2 moveInput;
    private bool running;

    // Movimiento y salto
    private Vector3 horizontalVelocity;
    private float verticalVelocity;
    private bool groundedNow;
    private bool jumpHeld;
    private float groundedTimer;
    private float holdTimer;
    private float fallTimer;

    // Cornisa
    private Ledge currentLedge;
    private Ledge ignoredLedge;
    private float ledgeT;
    private float nextGrabTime;
    private float grabBlend = 1f;
    private float shimmyAmount;
    private Vector3 localGripOffset;
    private Vector3 grabStartPos;
    private Quaternion grabStartRot;

    // Subida
    private float climbTimer;
    private Vector3 climbStart;
    private Vector3 climbEnd;

    // Tableta
    private Tablet tablet;
    private bool hasTablet;
    private bool reading;
    private bool tabletGrabbed;
    private int upperLayer;
    private int pickupLayer;
    private float stillTimer;
    private float pickupTimer;
    private float attachT = 1f;
    private float socketTimer;
    private Vector3 pickupFaceDir;
    private Vector3 attachStartPos;
    private Quaternion attachStartRot;
    private Transform pendingSocket;

    // Lectura desde otros scripts
    public PlayerState State => state;
    public bool IsOnLedge => state == PlayerState.Ledge;
    public bool LedgeReady => state == PlayerState.Ledge && grabBlend >= 1f;
    public Ledge CurrentLedge => currentLedge;
    public float LedgeT => ledgeT;
    public bool HasTablet => hasTablet;
    public bool IsReading => reading;
    public bool IsPickingUp => state == PlayerState.PickUp;
    public bool TabletGrabbed => tabletGrabbed;
    public Tablet CurrentTablet => tablet;
    public bool IsRagdoll => state == PlayerState.Ragdoll;

    // Va de 0 a 1 mientras la mano se acerca a la tableta
    public float PickupReach
    {
        get
        {
            if (!IsPickingUp)
            {
                return 0f;
            }
            return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(pickupTimer / Mathf.Max(grabTime, 0.01f)));
        }
    }

    // La camara mira al personaje, o a la cadera si esta en ragdoll
    public Vector3 FocusPosition
    {
        get
        {
            return IsRagdoll ? ragdoll.FocusPoint : transform.position;
        }
    }

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        animator = GetComponentInChildren<Animator>();
        rigBuilder = GetComponentInChildren<RigBuilder>();
        ragdoll = GetComponent<RagdollController>();
        localGripOffset = transform.InverseTransformPoint(gripPoint.position);

        upperLayer = InitLayer(upperLayerName);
        pickupLayer = InitLayer(pickupLayerName);
    }

    private int InitLayer(string layerName)
    {
        int index = animator.GetLayerIndex(layerName);
        if (index < 0)
        {
            Debug.LogWarning("No existe la layer '" + layerName + "' en el Animator.");
        }
        else
        {
            animator.SetLayerWeight(index, 0f);
        }
        return index;
    }

    private void Update()
    {
        UpdateSocketSwap();
        UpdateLayers();

        switch (state)
        {
            case PlayerState.Ledge:
                UpdateLedge();
                return;
            case PlayerState.Climbing:
                UpdateClimb();
                return;
            case PlayerState.PickUp:
                UpdatePickup();
                return;
            case PlayerState.Ragdoll:
                // Lo controla RagdollController
                return;
        }

        UpdateLocomotion();
    }

    // ---------- Locomocion ----------

    private void UpdateLocomotion()
    {
        if (!controller.enabled)
        {
            controller.enabled = true;
        }

        groundedNow = CheckGround() && verticalVelocity <= 0.01f;
        groundedTimer = groundedNow ? coyoteTime : groundedTimer - Time.deltaTime;
        state = groundedTimer > 0f ? PlayerState.Grounded : PlayerState.Airborne;

        if (groundedNow)
        {
            ignoredLedge = null;
        }

        if (state == PlayerState.Airborne && verticalVelocity <= 1f && Time.time >= nextGrabTime)
        {
            Ledge candidate = FindLedge();
            if (candidate != null && CanGrab(candidate))
            {
                GrabLedge(candidate);
                return;
            }
        }

        // El ragdoll salta tras caer un tiempo seguido
        if (state == PlayerState.Airborne && verticalVelocity < -0.1f)
        {
            fallTimer += Time.deltaTime;
        }
        else
        {
            fallTimer = 0f;
        }

        if (fallTimer > ragdollFallTime)
        {
            StartRagdoll(horizontalVelocity + Vector3.up * verticalVelocity);
            return;
        }

        ApplyGravity();
        ApplyHorizontalMovement();
        controller.Move((horizontalVelocity + Vector3.up * verticalVelocity) * Time.deltaTime);

        Vector3 flatVelocity = controller.velocity;
        flatVelocity.y = 0f;
        animator.SetFloat("Speed", flatVelocity.magnitude, 0.1f, Time.deltaTime);
        animator.SetBool("Grounded", groundedNow);
        animator.SetFloat("VerticalVel", verticalVelocity);

        UpdateTabletState();
    }

    private bool CheckGround()
    {
        Vector3 bottom = transform.position + controller.center
                       + Vector3.down * (controller.height * 0.5f - controller.radius);

        return Physics.CheckSphere(bottom + Vector3.down * groundCheckDistance,
                                   controller.radius * 0.95f, groundMask, QueryTriggerInteraction.Ignore);
    }

    private void ApplyGravity()
    {
        if (groundedNow)
        {
            verticalVelocity = GroundedStick;
            return;
        }

        float g = Gravity;

        // Mantener el boton alarga el salto mientras se sube
        if (jumpHeld && verticalVelocity > 0f && holdTimer < maxHoldTime)
        {
            g *= heldGravityMultiplier;
            holdTimer += Time.deltaTime;
        }

        verticalVelocity = Mathf.Max(verticalVelocity + g * Time.deltaTime, maxFallSpeed);
    }

    private void ApplyHorizontalMovement()
    {
        Vector3 dir = Vector3.zero;

        if (moveInput.sqrMagnitude > 0.01f)
        {
            Transform cam = Camera.main != null ? Camera.main.transform : transform;
            Vector3 forward = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
            Vector3 right = Vector3.ProjectOnPlane(cam.right, Vector3.up).normalized;
            dir = (right * moveInput.x + forward * moveInput.y).normalized;
        }

        Vector3 target = dir * (running ? runSpeed : walkSpeed);
        horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, target, acceleration * Time.deltaTime);

        if (dir != Vector3.zero)
        {
            Quaternion targetRotation = Quaternion.LookRotation(dir);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRotation, rotationSpeed * Time.deltaTime);
        }
    }

    // Deja al personaje en el suelo sin velocidades ni saltos pendientes
    private void ResetToGrounded()
    {
        horizontalVelocity = Vector3.zero;
        verticalVelocity = GroundedStick;
        groundedNow = true;
        groundedTimer = coyoteTime;
        jumpHeld = false;
        holdTimer = 0f;
        fallTimer = 0f;
        state = PlayerState.Grounded;
    }

    // ---------- Cornisa ----------

    private Ledge FindLedge()
    {
        Vector3 center = gripPoint.position + transform.forward * sensorForward;
        int count = Physics.OverlapSphereNonAlloc(center, sensorRadius, hits, ledgeMask, QueryTriggerInteraction.Collide);

        Ledge best = null;
        float bestDistance = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            Ledge ledge = hits[i].GetComponentInParent<Ledge>();
            if (ledge == null || ledge == ignoredLedge)
            {
                continue;
            }

            float distance = Vector3.Distance(ledge.ClosestPoint(gripPoint.position), gripPoint.position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = ledge;
            }
        }

        return best;
    }

    private bool CanGrab(Ledge ledge)
    {
        Vector3 edge = ledge.ClosestPoint(gripPoint.position);

        // Positivo si las manos quedan por debajo del borde
        float handsToEdge = edge.y - gripPoint.position.y;
        if (handsToEdge < -maxHandsAboveEdge || handsToEdge > maxHandsBelowEdge)
        {
            return false;
        }

        // Solo se agarra desde el lado de fuera de la pared
        Vector3 toPlayer = transform.position - edge;
        if (Vector3.Dot(toPlayer, ledge.Normal) < 0f)
        {
            return false;
        }

        return Vector3.ProjectOnPlane(toPlayer, Vector3.up).magnitude < maxGrabDistance;
    }

    private void GrabLedge(Ledge ledge)
    {
        currentLedge = ledge;
        state = PlayerState.Ledge;
        verticalVelocity = 0f;
        horizontalVelocity = Vector3.zero;
        jumpHeld = false;
        fallTimer = 0f;
        ledgeT = ledge.GetT(gripPoint.position);

        controller.enabled = false;
        grabStartPos = transform.position;
        grabStartRot = transform.rotation;
        grabBlend = 0f;
        shimmyAmount = 0f;

        // Colgado la tableta se guarda en la espalda
        stillTimer = 0f;
        SetReading(false);

        animator.ResetTrigger("Jump");
        animator.ResetTrigger("ClimbUp");
        animator.SetBool("Grounded", false);
        animator.SetFloat("Shimmy", 0f);
        animator.SetBool("Climbing", false);
        animator.SetBool("Hanging", true);
    }

    private void UpdateLedge()
    {
        bool blending = grabBlend < 1f;
        float horizontal = blending ? 0f : moveInput.x;

        // La derecha del personaje puede ir en cualquier sentido respecto al eje de la cornisa
        float side = Mathf.Sign(Vector3.Dot(transform.right, currentLedge.Axis));
        float length = Vector3.Distance(currentLedge.left.position, currentLedge.right.position);
        float newT = Mathf.Clamp01(ledgeT + horizontal * side * shimmySpeed * Time.deltaTime / length);

        // En los extremos no se reproduce el desplazamiento
        float animValue = Mathf.Approximately(newT, ledgeT) ? 0f : horizontal;
        ledgeT = newT;

        animator.SetFloat("Shimmy", animValue, 0.1f, Time.deltaTime);
        shimmyAmount = Mathf.MoveTowards(shimmyAmount, Mathf.Abs(animValue), Time.deltaTime * 8f);

        Quaternion rotation = Quaternion.LookRotation(-currentLedge.Normal);
        Vector3 position = currentLedge.PointAt(ledgeT) + currentLedge.Normal * hangDistance
                         - rotation * localGripOffset + Vector3.down * (shimmyYOffset * shimmyAmount);

        if (blending)
        {
            grabBlend = Mathf.Min(1f, grabBlend + Time.deltaTime / grabBlendTime);
            float s = Mathf.SmoothStep(0f, 1f, grabBlend);
            position = Vector3.Lerp(grabStartPos, position, s);
            rotation = Quaternion.Slerp(grabStartRot, rotation, s);
        }

        transform.SetPositionAndRotation(position, rotation);
    }

    // Lo comparten soltarse y terminar de subir
    private void LeaveLedge()
    {
        ignoredLedge = currentLedge;
        currentLedge = null;
        controller.enabled = true;
        nextGrabTime = Time.time + grabCooldown;

        animator.SetBool("Hanging", false);
        animator.SetBool("Climbing", false);
        animator.SetFloat("Shimmy", 0f);
    }

    private void ReleaseLedge()
    {
        LeaveLedge();
        verticalVelocity = -1f;
        groundedTimer = 0f;
        state = PlayerState.Airborne;
    }

    private void TryClimb()
    {
        if (currentLedge == null || currentLedge.topPoint == null)
        {
            return;
        }

        // Destino sobre la cornisa, un poco hacia dentro y a la altura del punto superior
        Vector3 top = currentLedge.PointAt(ledgeT) - currentLedge.Normal * topInset;
        top.y = currentLedge.topPoint.position.y;

        // Si no cabe la cápsula arriba, no se sube
        Vector3 bottomPoint = top + Vector3.up * (controller.radius + 0.1f);
        Vector3 topPoint = top + Vector3.up * (controller.height - controller.radius);
        if (Physics.CheckCapsule(bottomPoint, topPoint, controller.radius * 0.9f, groundMask, QueryTriggerInteraction.Ignore))
        {
            return;
        }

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

        // Primero sube en vertical y después avanza sobre la cornisa
        Vector3 mid = new Vector3(climbStart.x, climbEnd.y, climbStart.z);
        if (t < verticalPhase)
        {
            transform.position = Vector3.Lerp(climbStart, mid, Mathf.SmoothStep(0f, 1f, t / verticalPhase));
        }
        else
        {
            float forwardT = (t - verticalPhase) / (1f - verticalPhase);
            transform.position = Vector3.Lerp(mid, climbEnd, Mathf.SmoothStep(0f, 1f, forwardT));
        }

        if (t < 1f)
        {
            return;
        }

        transform.position = climbEnd;
        LeaveLedge();
        ResetToGrounded();
        animator.SetBool("Grounded", true);
    }

    // ---------- Ragdoll ----------

    private void StartRagdoll(Vector3 velocity)
    {
        jumpHeld = false;
        stillTimer = 0f;
        SetReading(false);
        state = PlayerState.Ragdoll;
        ragdoll.Begin(velocity);
    }

    // Lanza el ragdoll desde el suelo
    public void DebugRagdoll(Vector3 velocity)
    {
        if (state == PlayerState.Grounded)
        {
            StartRagdoll(velocity);
        }
    }

    // Lo llama RagdollController cuando devuelve el control
    public void EndRagdoll()
    {
        ResetToGrounded();
        stillTimer = 0f;
        ignoredLedge = null;
        nextGrabTime = Time.time + grabCooldown;
    }

    // ---------- Input ----------

    private void OnMove(InputValue value)
    {
        moveInput = value.Get<Vector2>();
    }

    private void OnRun(InputValue value)
    {
        running = value.isPressed;
    }

    private void OnDrop(InputValue value)
    {
        if (value.isPressed && LedgeReady)
        {
            ReleaseLedge();
        }
    }

    private void OnJump(InputValue value)
    {
        if (!value.isPressed)
        {
            jumpHeld = false;
            return;
        }

        // Colgado, saltar significa subir
        if (state == PlayerState.Ledge)
        {
            if (LedgeReady)
            {
                TryClimb();
            }
            return;
        }

        if (state != PlayerState.Grounded)
        {
            return;
        }

        verticalVelocity = Mathf.Sqrt(minJumpHeight * -2f * Gravity);
        groundedTimer = 0f;
        groundedNow = false;
        jumpHeld = true;
        holdTimer = 0f;
        animator.SetTrigger("Jump");
    }

    private void OnInteract(InputValue value)
    {
        if (!value.isPressed || state != PlayerState.Grounded || hasTablet)
        {
            return;
        }

        Tablet nearest = FindTablet();
        if (nearest != null)
        {
            StartPickup(nearest);
        }
    }

    // ---------- Tableta ----------

    // Las capas de tableta solo pesan cuando hacen falta, para que no tapen la capa base
    private void UpdateLayers()
    {
        if (!animator.enabled)
        {
            return;
        }

        FadeLayer(upperLayer, animator.GetBool("Reading") ? 1f : 0f, 6f);

        if (state != PlayerState.PickUp)
        {
            FadeLayer(pickupLayer, 0f, 4f);
        }
    }

    private void FadeLayer(int layer, float target, float speed)
    {
        if (layer < 0)
        {
            return;
        }

        float weight = animator.GetLayerWeight(layer);
        animator.SetLayerWeight(layer, Mathf.MoveTowards(weight, target, speed * Time.deltaTime));
    }

    private Vector3 PickupCenter()
    {
        return transform.position + Vector3.up * 0.9f + transform.forward * 0.4f;
    }

    private Tablet FindTablet()
    {
        Vector3 center = PickupCenter();
        int count = Physics.OverlapSphereNonAlloc(center, pickupRadius, hits, tabletMask, QueryTriggerInteraction.Collide);

        Tablet best = null;
        float bestDistance = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            Tablet candidate = hits[i].GetComponentInParent<Tablet>();
            if (candidate == null)
            {
                continue;
            }

            float distance = (candidate.transform.position - center).sqrMagnitude;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }
        }

        return best;
    }

    private void StartPickup(Tablet target)
    {
        tablet = target;
        state = PlayerState.PickUp;
        horizontalVelocity = Vector3.zero;
        pickupTimer = 0f;
        tabletGrabbed = false;

        // La direccion se guarda ahora porque luego la tableta pasa a ser hija del personaje
        pickupFaceDir = Vector3.ProjectOnPlane(target.transform.position - transform.position, Vector3.up);
        pickupFaceDir = pickupFaceDir.sqrMagnitude > 0.0001f ? pickupFaceDir.normalized : transform.forward;

        // Cuanto mas alta esta la tableta, menos se agacha el clip
        float height = target.transform.position.y - transform.position.y;
        float weight = Mathf.Clamp01(Mathf.InverseLerp(highTabletHeight, lowTabletHeight, height));
        if (pickupLayer >= 0)
        {
            animator.SetLayerWeight(pickupLayer, Mathf.Max(minPickupWeight, weight));
        }

        animator.SetBool("PickingUp", true);
        animator.SetTrigger("PickUp");
    }

    private void UpdatePickup()
    {
        horizontalVelocity = Vector3.zero;
        transform.rotation = Quaternion.RotateTowards(transform.rotation,
            Quaternion.LookRotation(pickupFaceDir), rotationSpeed * Time.deltaTime);

        animator.SetFloat("Speed", 0f, 0.1f, Time.deltaTime);
        animator.SetBool("Grounded", true);

        pickupTimer += Time.deltaTime;

        // La tableta pasa a la mano cuando esta llega, o pasado un tiempo maximo
        bool timeToGrab = pickupTimer >= grabTime;
        bool giveUpWaiting = pickupTimer >= grabTime + grabMaxWait;
        if (!tabletGrabbed && timeToGrab && (HandReachedTablet() || giveUpWaiting))
        {
            AttachTablet(handSocket);
            tabletGrabbed = true;
            animator.SetBool("Reading", true);
        }

        // Si te mueves tras agarrarla recuperas el control sin esperar al clip
        bool wantsToMove = tabletGrabbed && pickupTimer >= grabTime + postGrabLock && moveInput.sqrMagnitude > 0.04f;
        if (wantsToMove || pickupTimer >= pickupDuration)
        {
            FinishPickup();
        }
    }

    private bool HandReachedTablet()
    {
        Vector3 grip = tablet.GripRight != null ? tablet.GripRight.transform.position : tablet.transform.position;
        return Vector3.Distance(handSocket.position, grip) <= grabReachDistance;
    }

    private void FinishPickup()
    {
        animator.SetBool("PickingUp", false);
        animator.ResetTrigger("PickUp");

        // Reiniciar el rig evita que el brazo se quede atascado tras la recogida
        if (rigBuilder != null)
        {
            rigBuilder.enabled = false;
            rigBuilder.enabled = true;
        }

        if (!tabletGrabbed)
        {
            AttachTablet(handSocket);
        }

        hasTablet = true;
        reading = true;
        animator.SetBool("Reading", true);
        stillTimer = readDelay;
        ResetToGrounded();
    }

    private void AttachTablet(Transform socket)
    {
        tablet.SetHeld(true);

        // Se conserva la pose en el mundo y se lleva suavemente al socket
        Transform tabletTransform = tablet.transform;
        tabletTransform.SetParent(socket, true);
        attachStartPos = tabletTransform.localPosition;
        attachStartRot = tabletTransform.localRotation;
        attachT = 0f;
    }

    private void LateUpdate()
    {
        if (tablet == null || attachT >= 1f)
        {
            return;
        }

        attachT = Mathf.Min(1f, attachT + Time.deltaTime / Mathf.Max(attachBlendTime, 0.01f));
        float s = Mathf.SmoothStep(0f, 1f, attachT);
        tablet.transform.localPosition = Vector3.Lerp(attachStartPos, Vector3.zero, s);
        tablet.transform.localRotation = Quaternion.Slerp(attachStartRot, Quaternion.identity, s);
    }

    // Quieto lee con la tableta en la mano, y al moverse la guarda en la espalda
    private void UpdateTabletState()
    {
        if (!hasTablet)
        {
            return;
        }

        bool still = groundedNow && moveInput.sqrMagnitude < 0.01f && horizontalVelocity.sqrMagnitude < 0.05f;
        stillTimer = still ? stillTimer + Time.deltaTime : 0f;
        SetReading(stillTimer >= readDelay);
    }

    private void SetReading(bool value)
    {
        if (reading == value)
        {
            return;
        }

        reading = value;
        animator.SetBool("Reading", value);

        if (hasTablet)
        {
            pendingSocket = value ? handSocket : backSocket;
            socketTimer = value ? handDelay : backDelay;
        }
    }

    // El cambio entre mano y espalda se aplica con un pequeño retardo
    private void UpdateSocketSwap()
    {
        if (pendingSocket == null)
        {
            return;
        }

        socketTimer -= Time.deltaTime;
        if (socketTimer > 0f)
        {
            return;
        }

        AttachTablet(pendingSocket);
        pendingSocket = null;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(PickupCenter(), pickupRadius);

        if (gripPoint == null)
        {
            return;
        }

        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(gripPoint.position + transform.forward * sensorForward, sensorRadius);
    }
}