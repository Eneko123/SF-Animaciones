using UnityEngine;

public class Ledge : MonoBehaviour
{
    public Transform left;
    public Transform right;
    public Transform topPoint;

    // Hacia fuera de la pared (eje azul del cubo)
    public Vector3 Normal => transform.forward;
    // Dirección de left a right
    public Vector3 Axis => (right.position - left.position).normalized;

    // Posición 0..1 del punto más cercano a 'pos' dentro del tramo
    public float GetT(Vector3 pos)
    {
        Vector3 seg = right.position - left.position;
        float t = Vector3.Dot(pos - left.position, seg) / seg.sqrMagnitude;
        return Mathf.Clamp01(t);
    }

    // Punto del borde para un valor t entre 0 y 1
    public Vector3 PointAt(float t) => Vector3.Lerp(left.position, right.position, t);

    // Punto del borde más cercano a una posición
    public Vector3 ClosestPoint(Vector3 pos) => PointAt(GetT(pos));

    private void OnDrawGizmos()
    {
        if (left == null || right == null) return;
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(left.position, right.position);
        Gizmos.color = Color.blue;
        Vector3 mid = (left.position + right.position) * 0.5f;
        Gizmos.DrawLine(mid, mid + Normal * 0.5f);
    }
}