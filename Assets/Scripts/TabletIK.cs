using UnityEngine;
using UnityEngine.Animations.Rigging;

// Rig de la tableta: la mano derecha va al punto de agarre mientras se recoge
// y la cabeza mira a la tableta al recogerla y al leer.
public class TabletIK : MonoBehaviour
{
    [Header("Constraints (dentro de TabletRig)")]
    [SerializeField] private TwoBoneIKConstraint rightHandIK;
    [SerializeField] private MultiAimConstraint headAim;

    [Header("Targets")]
    [SerializeField] private Transform rightHandTarget;
    [SerializeField] private Transform headTarget;

    [Header("Mano al agarrar")]
    [Tooltip("Ajuste fino sobre la orientación automática (dedos hacia delante, palma hacia abajo). " +
             "Z=180: palma hacia arriba. Y=180: dedos hacia atrás. X: inclina la muñeca.")]
    [SerializeField] private Vector3 handEulerOffset = Vector3.zero;
    [Tooltip("Desplazamiento de la muñeca respecto al punto de agarre, en ejes (derecha, arriba, delante) del personaje")]
    [SerializeField] private Vector3 handPositionOffset = new Vector3(0f, 0.03f, -0.08f);

    [Header("Ajuste")]
    [SerializeField] private float blendSpeed = 6f;
    [Range(0f, 1f)]
    [SerializeField] private float headWeight = 0.8f;

    private Player player;
    private Quaternion handCalibInv = Quaternion.identity;
    private bool calibrated;

    private void Awake()
    {
        player = GetComponent<Player>();
        CalibrateHand();
    }

    // Busca que ejes de la mano son los dedos y el dorso usando los huesos de los dedos,
    // asi la orientación no depende de como venga orientado el hueso en el rig.
    private void CalibrateHand()
    {
        Animator anim = GetComponentInChildren<Animator>();
        Transform hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
        Transform middle = anim.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
        Transform index = anim.GetBoneTransform(HumanBodyBones.RightIndexProximal);
        Transform little = anim.GetBoneTransform(HumanBodyBones.RightLittleProximal);

        Vector3 fingers = hand.InverseTransformPoint(middle.position).normalized;
        Vector3 across = hand.InverseTransformPoint(little.position) - hand.InverseTransformPoint(index.position);
        Vector3 back = Vector3.Cross(fingers, across);

        handCalibInv = Quaternion.Inverse(Quaternion.LookRotation(fingers, back));
        calibrated = true;
    }

    private void LateUpdate()
    {
        Tablet tablet = player.CurrentTablet;
        float rightWeight = 0f;
        float headTargetWeight = 0f;

        if (tablet != null)
        {
            tablet.UpdateGrips();

            if (rightHandTarget != null && tablet.GripRight != null)
            {
                // Los dedos miran hacia donde mira el personaje y la palma hacia abajo
                Vector3 forward = Vector3.ProjectOnPlane(player.transform.forward, Vector3.up).normalized;
                Quaternion world = Quaternion.LookRotation(forward, Vector3.up);

                Vector3 position = tablet.GripRight.transform.position + world * handPositionOffset;
                Quaternion rotation = tablet.GripRight.transform.rotation;
                if (calibrated)
                {
                    rotation = world * Quaternion.Euler(handEulerOffset) * handCalibInv;
                }

                rightHandTarget.SetPositionAndRotation(position, rotation);
            }

            if (headTarget != null)
            {
                headTarget.position = tablet.transform.position;
            }

            if (player.IsPickingUp)
            {
                rightWeight = player.TabletGrabbed ? 0f : player.PickupReach;
                headTargetWeight = headWeight;
            }
            else if (player.HasTablet && player.IsReading)
            {
                headTargetWeight = headWeight;
            }
        }

        Blend(rightHandIK, rightWeight);
        Blend(headAim, headTargetWeight);
    }

    private void Blend(IRigConstraint constraint, float target)
    {
        if (constraint == null)
        {
            return;
        }

        constraint.weight = Mathf.MoveTowards(constraint.weight, target, blendSpeed * Time.deltaTime);
    }
}