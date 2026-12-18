using UnityEngine;
using UnityEngine.Animations.Rigging;

// Pone las dos manos sobre el borde de la cornisa mediante Animation Rigging.
// Va en el mismo objeto que el script Player.
public class LedgeHandIK : MonoBehaviour
{
    [Header("Rig")]
    [SerializeField] private Rig handsRig;                    // el Rig que contiene los dos Two Bone IK
    [SerializeField] private Transform leftHandTarget;
    [SerializeField] private Transform rightHandTarget;

    [Header("Ajuste")]
    [SerializeField] private float handSeparation = 0.3f;     // distancia entre manos a lo largo del borde
    [SerializeField] private Vector3 leftHandEuler = new Vector3(0, 0, 0);   // rotación extra, ajusta en Play
    [SerializeField] private Vector3 rightHandEuler = new Vector3(0, 0, 0);
    [SerializeField] private float blendSpeed = 8f;

    private Player player;

    private void Awake() => player = GetComponent<Player>();

    private void LateUpdate()
    {
        float targetWeight = player.LedgeReady ? 1f : 0f;
        handsRig.weight = Mathf.MoveTowards(handsRig.weight, targetWeight, blendSpeed * Time.deltaTime);

        if (!player.IsOnLedge || player.CurrentLedge == null) return;

        Ledge ledge = player.CurrentLedge;
        Vector3 center = ledge.PointAt(player.LedgeT);
        Vector3 side = transform.right * (handSeparation * 0.5f);   // "derecha" del personaje

        // Cada mano se queda sobre la línea del borde
        Vector3 l = ledge.ClosestPoint(center - side);
        Vector3 r = ledge.ClosestPoint(center + side);

        Quaternion baseRot = Quaternion.LookRotation(-ledge.Normal, Vector3.up);
        leftHandTarget.SetPositionAndRotation(l, baseRot * Quaternion.Euler(leftHandEuler));
        rightHandTarget.SetPositionAndRotation(r, baseRot * Quaternion.Euler(rightHandEuler));
    }
}