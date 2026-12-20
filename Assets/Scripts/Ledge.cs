using UnityEngine;

public class Ledge : MonoBehaviour
{
    public Transform left;
    public Transform right;
    public Transform topPoint;

    // Hacia fuera de la pared
    public Vector3 Normal
    {
        get
        {
            return transform.forward;
        }
    }

    // Direccion de left a right
    public Vector3 Axis
    {
        get
        {
            return (right.position - left.position).normalized;
        }
    }

    // Posicion entre 0 y 1 del punto del tramo mas cercano a pos
    public float GetT(Vector3 pos)
    {
        Vector3 segment = right.position - left.position;
        float t = Vector3.Dot(pos - left.position, segment) / segment.sqrMagnitude;
        return Mathf.Clamp01(t);
    }

    public Vector3 PointAt(float t)
    {
        return Vector3.Lerp(left.position, right.position, t);
    }

    public Vector3 ClosestPoint(Vector3 pos)
    {
        return PointAt(GetT(pos));
    }

    private void OnDrawGizmos()
    {
        if (left == null || right == null)
        {
            return;
        }

        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(left.position, right.position);

        Gizmos.color = Color.blue;
        Vector3 middle = (left.position + right.position) * 0.5f;
        Gizmos.DrawLine(middle, middle + Normal * 0.5f);
    }
}