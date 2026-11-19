using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

// Mueve la cámara con la cabeza (visor) del Quest.
public class PoseCabeza : MonoBehaviour
{
    readonly List<InputDevice> devices = new List<InputDevice>();

    void OnEnable() { Application.onBeforeRender += Actualizar; }
    void OnDisable() { Application.onBeforeRender -= Actualizar; }
    void Update() { Actualizar(); }

    void Actualizar()
    {
        InputDevices.GetDevicesAtXRNode(XRNode.CenterEye, devices);
        if (devices.Count == 0) return;
        if (devices[0].TryGetFeatureValue(CommonUsages.centerEyePosition, out Vector3 p))
            transform.localPosition = p;
        if (devices[0].TryGetFeatureValue(CommonUsages.centerEyeRotation, out Quaternion r))
            transform.localRotation = r;
    }
}
