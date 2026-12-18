using UnityEngine;
using UnityEngine.InputSystem;

// Cámara en tercera persona: el pivote (independiente del personaje) recibe yaw y pitch
// y sigue al personaje. El cuerpo NO gira con el ratón; lo orienta Player según el movimiento.
// Este script va en el personaje (necesita PlayerInput). CameraPivot NO debe ser hijo del personaje.
[RequireComponent(typeof(PlayerInput))]
public class PlayerLook : MonoBehaviour
{
    [SerializeField] private Transform cameraPivot;

    [Header("Mando (grados por segundo)")]
    [SerializeField] private float stickSpeed = 220f;

    [Header("Ratón (grados por píxel)")]
    [SerializeField] private float mouseSensitivity = 0.07f;

    [SerializeField] private float minPitch = -20f;
    [SerializeField] private float maxPitch = 70f;
    [SerializeField] private bool invertY = false;

    private InputAction lookAction;
    private Vector2 lookInput;
    private bool fromMouse;
    private float yaw;
    private float pitch;

    private void Awake()
    {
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

        cameraPivot.rotation = Quaternion.Euler(pitch, yaw, 0f);
    }
}