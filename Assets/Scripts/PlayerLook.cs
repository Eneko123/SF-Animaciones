using UnityEngine;
using UnityEngine.InputSystem;

// Cámara en tercera persona. El pivote recibe yaw y pitch y sigue al personaje.
[RequireComponent(typeof(PlayerInput))]
public class PlayerLook : MonoBehaviour
{
    [SerializeField] private Transform cameraPivot;
    [SerializeField] private Vector3 pivotOffset = new Vector3(0f, 1.5f, 0f);

    [Header("Mando (grados por segundo)")]
    [SerializeField] private float stickSpeed = 220f;

    [Header("Ratón (grados por píxel)")]
    [SerializeField] private float mouseSensitivity = 0.07f;

    [SerializeField] private float minPitch = -20f;
    [SerializeField] private float maxPitch = 70f;
    [SerializeField] private bool invertY = false;

    private Player player;
    private InputAction lookAction;
    private Vector2 lookInput;
    private bool fromMouse;
    private float yaw;
    private float pitch;

    private void Awake()
    {
        player = GetComponent<Player>();
        lookAction = GetComponent<PlayerInput>().actions["Look"];
        yaw = cameraPivot.eulerAngles.y;
        pitch = 15f;
    }

    private void OnLook(InputValue value)
    {
        lookInput = value.Get<Vector2>();
        fromMouse = lookAction.activeControl != null && lookAction.activeControl.device is Mouse;
    }

    private void LateUpdate()
    {
        Vector2 delta;

        // El raton da un desplazamiento por frame, el mando una velocidad
        if (fromMouse)
        {
            delta = lookInput * mouseSensitivity;
            lookInput = Vector2.zero;
        }
        else
        {
            delta = lookInput * stickSpeed * Time.deltaTime;
        }

        yaw += delta.x;
        pitch = Mathf.Clamp(pitch + (invertY ? delta.y : -delta.y), minPitch, maxPitch);

        cameraPivot.position = player.FocusPosition + pivotOffset;
        cameraPivot.rotation = Quaternion.Euler(pitch, yaw, 0f);
    }
}