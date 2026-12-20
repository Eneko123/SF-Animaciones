using UnityEngine;

public class Tablet : MonoBehaviour
{
    public GameObject GripLeft;
    public GameObject GripRight;

    [Header("Ajuste de los puntos de agarre")]
    [SerializeField] private Vector3 gripLeftEuler;
    [SerializeField] private Vector3 gripRightEuler;
    [SerializeField] private float gripInset = 0f;

    private Collider[] cols;
    private Rigidbody rb;

    private void Awake()
    {
        cols = GetComponentsInChildren<Collider>();
        rb = GetComponent<Rigidbody>();
    }

    private void LateUpdate()
    {
        UpdateGrips();
    }

    public void UpdateGrips()
    {
        PlaceGrip(GripLeft, -0.5f, gripLeftEuler);
        PlaceGrip(GripRight, 0.5f, gripRightEuler);
    }

    private void PlaceGrip(GameObject grip, float side, Vector3 euler)
    {
        if (grip == null)
        {
            return;
        }

        Vector3 point = transform.TransformPoint(new Vector3(side, 0f, 0f));
        point -= transform.right * Mathf.Sign(side) * gripInset;
        grip.transform.SetPositionAndRotation(point, transform.rotation * Quaternion.Euler(euler));
    }

    // Mientras se sostiene no tiene fisica ni colliders
    public void SetHeld(bool held)
    {
        if (cols != null)
        {
            foreach (Collider col in cols)
            {
                col.enabled = !held;
            }
        }

        if (rb != null)
        {
            rb.isKinematic = held;
        }
    }
}