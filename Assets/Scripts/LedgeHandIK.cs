using UnityEngine;
using UnityEngine.Animations.Rigging;

public class LedgeHandIK : MonoBehaviour
{
    [Header("Rig")]
    [SerializeField] private Rig handsRig;
    [SerializeField] private Transform leftHandTarget;
    [SerializeField] private Transform rightHandTarget;

    [Header("Ajuste")]
    [SerializeField] private float handSeparation = 0.3f;
    [SerializeField] private Vector3 leftHandEuler = Vector3.zero;
    [SerializeField] private Vector3 rightHandEuler = Vector3.zero;
    [SerializeField] private float blendSpeed = 8f;

    private Player player;

    private void Awake()
    {
        player = GetComponent<Player>();
    }

    private void LateUpdate()
    {
        // El rig solo pesa cuando el personaje ya esta bien agarrado
        float targetWeight = player.LedgeReady ? 1f : 0f;
        handsRig.weight = Mathf.MoveTowards(handsRig.weight, targetWeight, blendSpeed * Time.deltaTime);

        if (!player.IsOnLedge || player.CurrentLedge == null)
        {
            return;
        }

        Ledge ledge = player.CurrentLedge;
        Vector3 center = ledge.PointAt(player.LedgeT);
        Vector3 side = transform.right * (handSeparation * 0.5f);

        // Cada mano se queda sobre la linea del borde
        Vector3 leftPoint = ledge.ClosestPoint(center - side);
        Vector3 rightPoint = ledge.ClosestPoint(center + side);

        Quaternion baseRotation = Quaternion.LookRotation(-ledge.Normal, Vector3.up);
        leftHandTarget.SetPositionAndRotation(leftPoint, baseRotation * Quaternion.Euler(leftHandEuler));
        rightHandTarget.SetPositionAndRotation(rightPoint, baseRotation * Quaternion.Euler(rightHandEuler));
    }
}