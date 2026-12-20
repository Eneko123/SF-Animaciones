using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Player))]
public class RagdollController : MonoBehaviour
{
    private enum Phase { Off, Simulating, GettingUp }

    [Header("Referencias")]
    [SerializeField] private Animator animator;
    [SerializeField] private RigBuilder rigBuilder;

    [Header("Estabilidad antes de levantarse")]
    [SerializeField] private float minRagdollTime = 1f;
    [SerializeField] private float stableTime = 1f;
    [SerializeField] private float maxLinearSpeed = 0.25f;
    [SerializeField] private float maxAngularSpeed = 3f;
    [SerializeField] private float hipsGroundDistance = 0.6f;
    [Tooltip("Suelo y obstaculos. Los colliders del propio personaje se ignoran solos.")]
    [SerializeField] private LayerMask obstacleMask = ~0;

    [Header("Levantarse")]
    [SerializeField] private string getUpFaceUpState = "GetUp_FaceUp";
    [SerializeField] private string getUpFaceDownState = "GetUp_FaceDown";
    [SerializeField] private float faceUpYawOffset = 0f;
    [SerializeField] private float faceDownYawOffset = 0f;
    [SerializeField] private float groundOffsetY = 0f;
    [SerializeField] private float blendTime = 0.4f;
    [SerializeField] private float getUpTimeout = 8f;
    [SerializeField] private float searchRadius = 1f;

    [Header("Reinicio")]
    [SerializeField] private Key restartKey = Key.R;
    [SerializeField] private float killY = -50f;

    [Header("Pruebas")]
    [SerializeField] private Key testForwardKey = Key.G;
    [SerializeField] private Key testBackKey = Key.H;
    [SerializeField] private float testPush = 4f;

    private Player player;
    private CharacterController cc;
    private Transform hips;
    private Transform chest;
    private Transform head;
    private Transform leftFoot;
    private Transform rightFoot;

    private Rigidbody[] bodies;
    private Collider[] cols;
    private Vector3[] worldPos;
    private Quaternion[] worldRot;
    private Vector3[] savedPos;
    private Quaternion[] savedRot;
    private readonly Collider[] overlaps = new Collider[16];
    private readonly RaycastHit[] rayHits = new RaycastHit[8];

    // Medidas tomadas con el personaje de pie
    private Vector3 frontLocal;
    private float hipsHeight;
    private float ankleHeight;
    private Vector3 startPos;
    private Quaternion startRot;

    private Phase phase = Phase.Off;
    private float timer;
    private float stableTimer;
    private float retryTimer;
    private float blendT;
    private float getUpTimer;
    private bool blocked;
    private int getUpHash;
    private float getUpGroundY;
    private float baseY;
    private float yOffset;

    // Punto al que mira la camara durante el ragdoll
    public Vector3 FocusPoint
    {
        get
        {
            return hips.position - Vector3.up * hipsHeight;
        }
    }

    private void Awake()
    {
        player = GetComponent<Player>();
        cc = GetComponent<CharacterController>();

        if (animator == null)
        {
            animator = GetComponentInChildren<Animator>();
        }
        if (rigBuilder == null)
        {
            rigBuilder = GetComponentInChildren<RigBuilder>();
        }

        hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        if (chest == null)
        {
            chest = animator.GetBoneTransform(HumanBodyBones.Spine);
        }
        head = animator.GetBoneTransform(HumanBodyBones.Head);
        leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);

        bodies = hips.GetComponentsInChildren<Rigidbody>(true);

        List<Collider> colliderList = new List<Collider>();
        foreach (Rigidbody body in bodies)
        {
            colliderList.AddRange(body.GetComponents<Collider>());
        }
        cols = colliderList.ToArray();

        worldPos = new Vector3[bodies.Length];
        worldRot = new Quaternion[bodies.Length];
        savedPos = new Vector3[bodies.Length];
        savedRot = new Quaternion[bodies.Length];

        frontLocal = chest.InverseTransformDirection(transform.forward);
        hipsHeight = hips.position.y - transform.position.y;
        ankleHeight = Mathf.Max(0.02f, Mathf.Min(leftFoot.position.y, rightFoot.position.y) - transform.position.y);
        startPos = transform.position;
        startRot = transform.rotation;

        SetPhysics(false);
    }

    // ---------- Consultas fisicas ----------

    // Los colliders del propio personaje no cuentan como obstaculo
    private bool IsOwn(Collider other)
    {
        return other.transform.IsChildOf(transform);
    }

    private bool GroundRay(Vector3 origin, float distance, out RaycastHit best)
    {
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, rayHits, distance, obstacleMask, QueryTriggerInteraction.Ignore);

        best = default;
        float bestDistance = float.MaxValue;
        bool found = false;

        for (int i = 0; i < count; i++)
        {
            if (IsOwn(rayHits[i].collider) || rayHits[i].distance >= bestDistance)
            {
                continue;
            }

            bestDistance = rayHits[i].distance;
            best = rayHits[i];
            found = true;
        }

        return found;
    }

    // Comprueba si cabe la capsula del personaje de pie con los pies en feetPos
    private bool HasSpace(Vector3 feetPos)
    {
        float radius = cc.radius * 0.9f;
        float half = Mathf.Max(cc.height * 0.5f - radius, 0f);

        // La base queda un poco por encima del suelo, sea cual sea el centro del controller
        Vector3 center = feetPos + new Vector3(cc.center.x, 0f, cc.center.z) + Vector3.up * (0.1f + half + radius);

        int count = Physics.OverlapCapsuleNonAlloc(center - Vector3.up * half, center + Vector3.up * half, radius,
                                                   overlaps, obstacleMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (!IsOwn(overlaps[i]))
            {
                return false;
            }
        }

        return true;
    }

    private void SetPhysics(bool on)
    {
        foreach (Rigidbody body in bodies)
        {
            if (!on && !body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }

            body.isKinematic = !on;
            body.useGravity = on;
            body.detectCollisions = on;
        }

        foreach (Collider col in cols)
        {
            col.enabled = on;
        }
    }

    // ---------- Entrada en ragdoll ----------

    public void Begin(Vector3 velocity)
    {
        if (phase != Phase.Off)
        {
            return;
        }

        phase = Phase.Simulating;
        timer = 0f;
        stableTimer = 0f;
        retryTimer = 0f;
        blocked = false;

        if (rigBuilder != null)
        {
            rigBuilder.enabled = false;
        }

        // Sin Animator los huesos se quedan en su ultima pose y los mueve la física
        animator.enabled = false;
        cc.enabled = false;

        SetPhysics(true);
        foreach (Rigidbody body in bodies)
        {
            body.linearVelocity = velocity;
            body.angularVelocity = Vector3.zero;
        }
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;

        if (phase == Phase.Off)
        {
            // Teclas para provocar el ragdoll desde el suelo y probar las dos recuperaciones
            if (keyboard != null)
            {
                if (keyboard[testForwardKey].wasPressedThisFrame)
                {
                    player.DebugRagdoll(transform.forward * testPush);
                }
                else if (keyboard[testBackKey].wasPressedThisFrame)
                {
                    player.DebugRagdoll(-transform.forward * testPush);
                }
            }
            return;
        }

        bool restartPressed = keyboard != null && keyboard[restartKey].wasPressedThisFrame;
        if (restartPressed || hips.position.y < killY)
        {
            Restart();
            return;
        }

        if (phase == Phase.Simulating)
        {
            UpdateSimulating();
        }
        else
        {
            UpdateGettingUp();
        }
    }

    // ---------- Simulacion hasta quedar estable ----------

    private void UpdateSimulating()
    {
        timer += Time.deltaTime;

        // Un primer contacto no basta: todo el cuerpo tiene que estar quieto sobre el suelo un rato seguido
        if (timer >= minRagdollTime && IsStable() && GroundRay(hips.position, hipsGroundDistance, out _))
        {
            stableTimer += Time.deltaTime;
        }
        else
        {
            stableTimer = 0f;
        }

        if (stableTimer < stableTime)
        {
            return;
        }

        retryTimer -= Time.deltaTime;
        if (retryTimer > 0f)
        {
            return;
        }

        retryTimer = 0.25f;
        TryStartGetUp();
    }

    private bool IsStable()
    {
        foreach (Rigidbody body in bodies)
        {
            if (body.linearVelocity.magnitude > maxLinearSpeed || body.angularVelocity.magnitude > maxAngularSpeed)
            {
                return false;
            }
        }

        return true;
    }

    // ---------- Preparar la incorporacion ----------

    private void TryStartGetUp()
    {
        // Segun hacia donde mire el pecho respecto al cielo, esta boca arriba o boca abajo
        bool faceUp = Vector3.Dot(chest.TransformDirection(frontLocal), Vector3.up) > 0f;

        // La raiz se orienta segun la direccion del cuerpo caido
        Vector3 feet = (leftFoot.position + rightFoot.position) * 0.5f;
        Vector3 headToFeet = Vector3.ProjectOnPlane(feet - head.position, Vector3.up);
        if (headToFeet.sqrMagnitude < 0.04f)
        {
            headToFeet = transform.forward;
        }

        Quaternion rotation = Quaternion.LookRotation(faceUp ? headToFeet : -headToFeet, Vector3.up)
                            * Quaternion.Euler(0f, faceUp ? faceUpYawOffset : faceDownYawOffset, 0f);

        // La raiz se coloca bajo la cadera, donde ha quedado el cuerpo
        if (!GroundRay(hips.position + Vector3.up * 0.3f, hipsGroundDistance + 0.3f, out RaycastHit hit))
        {
            return;
        }
        Vector3 position = new Vector3(hips.position.x, hit.point.y + groundOffsetY, hips.position.z);

        // Si no cabe de pie se busca un hueco cerca, y si no lo hay se espera
        blocked = !FindFreeSpot(ref position);
        if (!blocked)
        {
            StartGetUp(faceUp, position, rotation);
        }
    }

    private bool FindFreeSpot(ref Vector3 position)
    {
        if (HasSpace(position))
        {
            return true;
        }

        Vector3 basePosition = position;

        for (int ring = 1; ring <= 3; ring++)
        {
            float distance = searchRadius * ring / 3f;

            for (int i = 0; i < 8; i++)
            {
                Vector3 candidate = basePosition + Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward * distance;

                if (!GroundRay(candidate + Vector3.up * 0.5f, 1.5f, out RaycastHit hit))
                {
                    continue;
                }

                candidate.y = hit.point.y + groundOffsetY;
                if (HasSpace(candidate))
                {
                    position = candidate;
                    return true;
                }
            }
        }

        return false;
    }

    private void StartGetUp(bool faceUp, Vector3 position, Quaternion rotation)
    {
        phase = Phase.GettingUp;

        // Se guarda la pose fisica, se apaga la fisica y se mueve la raiz bajo el cuerpo.
        // Los huesos vuelven a su sitio para que visualmente no cambie nada.
        for (int i = 0; i < bodies.Length; i++)
        {
            bodies[i].transform.GetPositionAndRotation(out worldPos[i], out worldRot[i]);
        }

        SetPhysics(false);
        transform.SetPositionAndRotation(position, rotation);

        for (int i = 0; i < bodies.Length; i++)
        {
            Transform bone = bodies[i].transform;
            bone.SetPositionAndRotation(worldPos[i], worldRot[i]);
            savedPos[i] = bone.localPosition;
            savedRot[i] = bone.localRotation;
        }

        animator.enabled = true;
        if (rigBuilder != null)
        {
            rigBuilder.enabled = true;
        }
        ResetAnimatorParams();

        string stateName = faceUp ? getUpFaceUpState : getUpFaceDownState;
        getUpHash = Animator.StringToHash(stateName);

        if (animator.HasState(0, getUpHash))
        {
            animator.Play(getUpHash, 0, 0f);
            animator.Update(0f);
        }

        getUpGroundY = position.y - groundOffsetY;
        baseY = position.y;
        yOffset = 0f;
        blendT = 0f;
        getUpTimer = 0f;
    }

    private void ResetAnimatorParams()
    {
        animator.ResetTrigger("Jump");
        animator.ResetTrigger("ClimbUp");
        animator.ResetTrigger("PickUp");
        animator.SetBool("Hanging", false);
        animator.SetBool("Climbing", false);
        animator.SetBool("PickingUp", false);
        animator.SetBool("Reading", false);
        animator.SetBool("Grounded", true);
        animator.SetFloat("Speed", 0f);
        animator.SetFloat("Shimmy", 0f);
        animator.SetFloat("VerticalVel", 0f);
    }

    // ---------- Incorporacion ----------

    // Va en LateUpdate para aplicarse despues de que el Animator escriba su pose
    private void LateUpdate()
    {
        if (phase != Phase.GettingUp)
        {
            return;
        }

        // Al principio se mezcla la pose fisica con la animacion
        if (blendT < 1f)
        {
            blendT = Mathf.Min(1f, blendT + Time.deltaTime / Mathf.Max(blendTime, 0.01f));
            float s = Mathf.SmoothStep(0f, 1f, blendT);

            for (int i = 0; i < bodies.Length; i++)
            {
                Transform bone = bodies[i].transform;
                bone.localRotation = Quaternion.Slerp(savedRot[i], bone.localRotation, s);

                if (bone == hips)
                {
                    bone.localPosition = Vector3.Lerp(savedPos[i], bone.localPosition, s);
                }
            }
        }

        // Si la pose deja los pies bajo el suelo, la raiz sube lo justo 
        float lowestFoot = Mathf.Min(leftFoot.position.y, rightFoot.position.y) - ankleHeight;
        float error = getUpGroundY - lowestFoot;
        yOffset = Mathf.Max(0f, yOffset + error * (1f - Mathf.Exp(-15f * Time.deltaTime)));

        Vector3 position = transform.position;
        position.y = baseY + yOffset;
        transform.position = position;
    }

    // Se devuelve el control cuando acaba el clip y la transición, y solo si cabe la capsula
    private void UpdateGettingUp()
    {
        getUpTimer += Time.deltaTime;

        AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
        bool transitioning = animator.IsInTransition(0);

        bool done;
        if (info.shortNameHash == getUpHash)
        {
            done = !transitioning && info.normalizedTime >= 1f;
        }
        else
        {
            done = !transitioning && getUpTimer > 0.2f;
        }

        if (!(done || getUpTimer > getUpTimeout) || blendT < 1f)
        {
            return;
        }

        blocked = !HasSpace(transform.position);
        if (blocked)
        {
            return;
        }

        cc.enabled = true;
        phase = Phase.Off;
        player.EndRagdoll();
    }

    // ---------- Reinicio ----------

    private void Restart()
    {
        SetPhysics(false);
        transform.SetPositionAndRotation(startPos, startRot);

        animator.enabled = true;
        animator.Rebind();

        if (rigBuilder != null)
        {
            rigBuilder.enabled = false;
            rigBuilder.enabled = true;
        }

        ResetAnimatorParams();
        animator.Update(0f);

        cc.enabled = true;
        phase = Phase.Off;
        blocked = false;
        player.EndRagdoll();
    }
}