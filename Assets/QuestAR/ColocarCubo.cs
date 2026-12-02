using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.OpenXR.Features.Meta;

// Apunta con el control derecho y presiona el GATILLO para colocar un cubo.
// Si el rayo toca una superficie detectada (piso, mesa, pared) el cubo se pone ahí;
// si no, aparece a 1 metro delante del control.
// Botón A: abre el mapeo del cuarto (Space Setup) sin salir de la app.
public class ColocarCubo : MonoBehaviour
{
    public GameObject cuboPrefab;
    public Transform origenTracking;   // "Camera Offset" del XR Origin
    public float tamano = 0.15f;
    public float distanciaSinSuperficie = 1f;
    public Behaviour detectorDeSuperficies; // ARPlaneManager, se activa al tener permiso
    public ARMeshManager detectorDeMalla;   // Global Mesh de Meta, se activa al tener permiso
    int trozosMalla;

    static readonly Color colorSuperficie = Color.green;   // superficie real (sensor de profundidad, cubo, plano)
    static readonly Color colorPiso = Color.yellow;        // piso virtual a la altura del piso real
    static readonly Color colorAire = Color.cyan;

    enum Golpe { Aire, PisoVirtual, Real }

    ARRaycastManager raycaster;                       // raycast de profundidad: funciona sin internet ni cuarto guardado
    readonly List<ARRaycastHit> hitsProfundidad = new List<ARRaycastHit>();

    // Busca la superficie más cercana: objetos con collider (cubos, planos), sensor de profundidad o piso virtual.
    Golpe BuscarSuperficie(Vector3 pos, Vector3 dir, out Vector3 punto, out Vector3 normal)
    {
        var tipo = Golpe.Aire; punto = default; normal = Vector3.up;
        float mejor = 10f;

        if (Physics.Raycast(pos, dir, out RaycastHit hit, mejor))
        { mejor = hit.distance; punto = hit.point; normal = hit.normal; tipo = Golpe.Real; }

        if (raycaster != null && raycaster.enabled &&
            raycaster.Raycast(new Ray(pos, dir), hitsProfundidad, UnityEngine.XR.ARSubsystems.TrackableType.Depth) &&
            hitsProfundidad.Count > 0)
        {
            var h = hitsProfundidad[0];
            float d = Vector3.Distance(pos, h.pose.position);
            if (d < mejor)
            {
                mejor = d; punto = h.pose.position; tipo = Golpe.Real;
                normal = h.pose.up;
                if (Vector3.Dot(normal, -dir) < 0f) normal = -normal;
            }
        }

        if (tipo == Golpe.Aire && origenTracking != null && dir.y < -0.01f)
        {
            float alturaPiso = origenTracking.position.y; // modo Floor: y=0 del tracking es el piso real
            float t = (alturaPiso - pos.y) / dir.y;
            if (t > 0f && t < mejor) { punto = pos + dir * t; normal = Vector3.up; tipo = Golpe.PisoVirtual; }
        }
        return tipo;
    }

    LineRenderer rayo;
    bool gatilloAntes, botonAAntes, mapeoPedido;
    float siguienteLog;
    Golpe ultimoGolpe;
    readonly List<InputDevice> devices = new List<InputDevice>();

    ARPlaneManager Planos => detectorDeSuperficies as ARPlaneManager;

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
            cb.PermissionDenied += _ => Debug.LogWarning("[QuestAR] Permiso USE_SCENE denegado: no habrá superficies.");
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
        rayo.material.color = colorAire;
    }

    void ActivarSuperficies()
    {
        if (ControlesApp.Instancia != null) ControlesApp.Instancia.ActivarOclusion(); // la profundidad necesita el mismo permiso
        if (detectorDeSuperficies == null) { Debug.LogWarning("[QuestAR] No hay ARPlaneManager asignado."); return; }
        detectorDeSuperficies.enabled = true;
        Debug.Log("[QuestAR] Detección de superficies activada.");

        if (detectorDeMalla != null && !detectorDeMalla.enabled)
        {
            detectorDeMalla.meshesChanged += e =>
            {
                trozosMalla = detectorDeMalla.meshes.Count;
                Debug.Log($"[QuestAR] Global Mesh: +{e.added.Count} nuevos, {e.updated.Count} actualizados, {e.removed.Count} quitados (total {trozosMalla})");
            };
            detectorDeMalla.enabled = true;
            Debug.Log("[QuestAR] Global Mesh activada.");
        }

        // El raycast de profundidad necesita el mismo permiso; se añade al XR Origin (lo requiere ARRaycastManager)
        if (raycaster == null)
        {
            var origen = FindAnyObjectByType<Unity.XR.CoreUtils.XROrigin>();
            if (origen != null)
            {
                raycaster = origen.GetComponent<ARRaycastManager>();
                if (raycaster == null) raycaster = origen.gameObject.AddComponent<ARRaycastManager>();
                Debug.Log("[QuestAR] Raycast de profundidad activado.");
            }
        }
    }

    // Abre el Space Setup del Quest desde la app. Al volver, se recargan las superficies.
    void PedirMapeo()
    {
        var sesion = FindAnyObjectByType<ARSession>();
        if (sesion != null && sesion.subsystem is MetaOpenXRSessionSubsystem meta && meta.TryRequestSceneCapture())
        {
            mapeoPedido = true;
            Debug.Log("[QuestAR] Abriendo Space Setup...");
        }
        else
            Debug.LogWarning("[QuestAR] No se pudo abrir Space Setup desde la app.");
    }

    void OnApplicationPause(bool pausa)
    {
        if (!pausa && mapeoPedido && detectorDeSuperficies != null)
        {
            mapeoPedido = false;
            // Reiniciar la detección para leer el cuarto recién mapeado
            detectorDeSuperficies.enabled = false;
            detectorDeSuperficies.enabled = true;
            if (detectorDeMalla != null) { detectorDeMalla.enabled = false; detectorDeMalla.enabled = true; }
            Debug.Log("[QuestAR] Space Setup terminado, recargando superficies.");
        }
    }

    void Update()
    {
        var planos = Planos;
        int cantidad = planos != null && planos.enabled ? planos.trackables.count : 0;

        if (Time.time >= siguienteLog)
        {
            siguienteLog = Time.time + 3f;
            var sub = planos != null ? planos.subsystem : null;
            Debug.Log($"[QuestAR] Superficies detectadas: {cantidad} (detector activo: {(planos != null && planos.enabled)}, " +
                      $"subsistema: {(sub == null ? "NULO" : sub.running ? "corriendo" : "detenido")}, " +
                      $"sesion: {ARSession.state}, " +
                      $"XR_FB_scene: {UnityEngine.XR.OpenXR.OpenXRRuntime.IsExtensionEnabled("XR_FB_scene")}, " +
                      $"XR_FB_spatial_entity: {UnityEngine.XR.OpenXR.OpenXRRuntime.IsExtensionEnabled("XR_FB_spatial_entity")}, " +
                      $"XR_META_spatial_entity_discovery: {UnityEngine.XR.OpenXR.OpenXRRuntime.IsExtensionEnabled("XR_META_spatial_entity_discovery")}, " +
                      $"raycast profundidad: {(raycaster == null ? "NULO" : raycaster.subsystem == null ? "sin subsistema" : raycaster.subsystem.running ? "corriendo" : "detenido")}, " +
                      $"XR_META_environment_raycast: {UnityEngine.XR.OpenXR.OpenXRRuntime.IsExtensionEnabled("XR_META_environment_raycast")}, " +
                      $"malla global: {(detectorDeMalla == null ? "NULA" : detectorDeMalla.subsystem == null ? "sin subsistema" : detectorDeMalla.subsystem.running ? "corriendo" : "detenida")} ({trozosMalla} trozos), " +
                      $"XR_META_spatial_entity_mesh: {UnityEngine.XR.OpenXR.OpenXRRuntime.IsExtensionEnabled("XR_META_spatial_entity_mesh")}, " +
                      $"rayo apunta a: {ultimoGolpe})");
        }

        InputDevices.GetDevicesAtXRNode(XRNode.RightHand, devices);
        if (devices.Count == 0) { rayo.enabled = false; return; }
        var mano = devices[0];

        mano.TryGetFeatureValue(CommonUsages.primaryButton, out bool botonA);
        if (botonA && !botonAAntes) PedirMapeo();
        botonAAntes = botonA;

        if (!mano.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 pos) ||
            !mano.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rot))
        { rayo.enabled = false; return; }

        if (origenTracking != null)
        {
            pos = origenTracking.TransformPoint(pos);
            rot = origenTracking.rotation * rot;
        }

        var dir = rot * Vector3.forward;
        var tipo = BuscarSuperficie(pos, dir, out Vector3 punto, out Vector3 normal);
        ultimoGolpe = tipo;
        bool toco = tipo != Golpe.Aire;
        if (!toco) punto = pos + dir * distanciaSinSuperficie;

        rayo.enabled = true;
        rayo.SetPosition(0, pos);
        rayo.SetPosition(1, punto);
        rayo.material.color = tipo == Golpe.Real ? colorSuperficie : tipo == Golpe.PisoVirtual ? colorPiso : colorAire;

        mano.TryGetFeatureValue(CommonUsages.triggerButton, out bool gatillo);
        if (gatillo && !gatilloAntes)
        {
            var cubo = Instantiate(cuboPrefab);
            cubo.transform.localScale = Vector3.one * tamano;
            var adelante = Vector3.ProjectOnPlane(dir, normal);
            if (adelante.sqrMagnitude < 0.001f) adelante = Vector3.Cross(normal, Vector3.right);
            cubo.transform.rotation = Quaternion.LookRotation(adelante, normal);
            cubo.transform.position = toco ? punto + normal * (tamano / 2f) : punto;
            if (ControlesApp.Instancia != null) ControlesApp.Instancia.Registrar(cubo); // color del menú y "Borrar todo"
            mano.SendHapticImpulse(0, 0.5f, 0.1f);
        }
        gatilloAntes = gatillo;
    }
}
