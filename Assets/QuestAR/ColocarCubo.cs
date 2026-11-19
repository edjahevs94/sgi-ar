using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

// Apunta con el control derecho y presiona el GATILLO para colocar un cubo.
// Si el rayo toca una superficie detectada (piso, mesa, pared) el cubo se pone ahí;
// si no, aparece a 1 metro delante del control.
public class ColocarCubo : MonoBehaviour
{
    public GameObject cuboPrefab;
    public Transform origenTracking;   // "Camera Offset" del XR Origin
    public float tamano = 0.15f;
    public float distanciaSinSuperficie = 1f;
    public Behaviour detectorDeSuperficies; // ARPlaneManager, se activa al tener permiso

    LineRenderer rayo;
    bool gatilloAntes;
    readonly List<InputDevice> devices = new List<InputDevice>();

    void Start()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        // Permiso para leer las superficies del cuarto (Space Setup del Quest)
        const string scene = "com.oculus.permission.USE_SCENE";
        if (UnityEngine.Android.Permission.HasUserAuthorizedPermission(scene))
            ActivarSuperficies();
        else
        {
            var cb = new UnityEngine.Android.PermissionCallbacks();
            cb.PermissionGranted += _ => ActivarSuperficies();
            UnityEngine.Android.Permission.RequestUserPermission(scene, cb);
        }
#else
        ActivarSuperficies();
#endif
        rayo = gameObject.AddComponent<LineRenderer>();
        rayo.positionCount = 2;
        rayo.startWidth = 0.005f;
        rayo.endWidth = 0.002f;
        rayo.material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        rayo.material.color = Color.cyan;
    }

    void ActivarSuperficies()
    {
        if (detectorDeSuperficies != null) detectorDeSuperficies.enabled = true;
    }

    void Update()
    {
        InputDevices.GetDevicesAtXRNode(XRNode.RightHand, devices);
        if (devices.Count == 0) { rayo.enabled = false; return; }
        var mano = devices[0];

        if (!mano.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 pos) ||
            !mano.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rot))
        { rayo.enabled = false; return; }

        if (origenTracking != null)
        {
            pos = origenTracking.TransformPoint(pos);
            rot = origenTracking.rotation * rot;
        }

        var dir = rot * Vector3.forward;
        Vector3 punto; Vector3 normal = Vector3.up; bool toco;
        if (Physics.Raycast(pos, dir, out RaycastHit hit, 10f))
        { punto = hit.point; normal = hit.normal; toco = true; }
        else
        { punto = pos + dir * distanciaSinSuperficie; toco = false; }

        rayo.enabled = true;
        rayo.SetPosition(0, pos);
        rayo.SetPosition(1, punto);

        mano.TryGetFeatureValue(CommonUsages.triggerButton, out bool gatillo);
        if (gatillo && !gatilloAntes)
        {
            var cubo = Instantiate(cuboPrefab);
            cubo.transform.localScale = Vector3.one * tamano;
            var adelante = Vector3.ProjectOnPlane(dir, normal);
            if (adelante.sqrMagnitude < 0.001f) adelante = Vector3.Cross(normal, Vector3.right);
            cubo.transform.rotation = Quaternion.LookRotation(adelante, normal);
            cubo.transform.position = toco ? punto + normal * (tamano / 2f) : punto;
            mano.SendHapticImpulse(0, 0.5f, 0.1f);
        }
        gatilloAntes = gatillo;
    }
}
