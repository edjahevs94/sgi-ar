using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Hands;

// Agarra objetos (el dado) con las MANOS, sin controles:
// junta el pulgar y el índice (pellizco) cerca del dado para agarrarlo,
// sepáralos para soltarlo. Si lo sueltas moviendo la mano, se lanza.
// Funciona con cualquier objeto que tenga Rigidbody + Collider.
public class AgarrarConManos : MonoBehaviour
{
    [Header("Objetos de la escena (puedes moverlos y editarlos)")]
    public Rigidbody dado;                // el dado que está en la escena
    public Transform marcadorIzquierdo;   // bolitas en la punta de los dedos
    public Transform marcadorDerecho;
    public Transform origenTracking;      // "Camera Offset" del XR Origin

    [Header("Ajustes")]
    public bool ponerDadoDelanteAlIniciar = true; // si no, se queda donde lo dejaste en la escena
    public float radioAgarre = 0.06f;     // qué tan cerca debe estar el pellizco del objeto
    public Color colorLibre = new Color(1f, 1f, 1f);
    public Color colorCerca = Color.green;

    const float DistPellizco = 0.02f;     // pulgar-índice < 2 cm = pellizco
    const float DistSoltar = 0.045f;      // > 4.5 cm = soltar (histéresis para que no tiemble)
    const int CapaSoporte = 2;            // "Ignore Raycast": el rayo del control no choca con las mesas invisibles

    class Mano
    {
        public bool pellizcando;
        public Rigidbody agarrado;
        public Pose offset;               // pose del objeto relativa a la mano al agarrarlo
        public Vector3 posAnterior, velocidad;
        public Transform marcador;        // bolita en la punta de los dedos
    }

    readonly Mano izquierda = new Mano(), derecha = new Mano();
    readonly List<XRHandSubsystem> subsistemas = new List<XRHandSubsystem>();
    readonly List<ARRaycastHit> hits = new List<ARRaycastHit>();
    readonly Collider[] cercanos = new Collider[16];
    XRHandSubsystem manos;
    ARRaycastManager raycaster;
    Material matLibre, matCerca;

    void Start()
    {
        matLibre = CrearMaterial(colorLibre);
        matCerca = CrearMaterial(colorCerca);
        izquierda.marcador = marcadorIzquierdo;
        derecha.marcador = marcadorDerecho;
        foreach (var mk in new[] { marcadorIzquierdo, marcadorDerecho })
            if (mk != null) mk.gameObject.SetActive(false);

        if (dado != null)
        {
            if (ponerDadoDelanteAlIniciar) PonerDelante(dado);
            else dado.isKinematic = true; // flota donde está hasta que lo agarres
        }
    }

    // Deja el dado flotando 40 cm delante de la vista hasta que lo agarres
    void PonerDelante(Rigidbody rb)
    {
        var cam = Camera.main != null ? Camera.main.transform : transform;
        var adelante = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
        if (adelante.sqrMagnitude < 0.01f) adelante = Vector3.forward;
        rb.isKinematic = true;
        rb.transform.SetPositionAndRotation(cam.position + adelante * 0.4f - Vector3.up * 0.15f, Quaternion.identity);
    }

    void Update()
    {
        if (manos == null || !manos.running)
        {
            SubsystemManager.GetSubsystems(subsistemas);
            manos = subsistemas.Count > 0 ? subsistemas[0] : null;
        }
        if (raycaster == null) raycaster = FindAnyObjectByType<ARRaycastManager>();

        if (manos != null && manos.running)
        {
            Procesar(manos.leftHand, izquierda);
            Procesar(manos.rightHand, derecha);
        }
        else
        {
            Mostrar(izquierda, false);
            Mostrar(derecha, false);
        }

        // Si el dado se cae por debajo del piso, vuelve delante de ti
        if (dado != null && origenTracking != null && dado.position.y < origenTracking.position.y - 1f)
            PonerDelante(dado);
    }

    void Procesar(XRHand hand, Mano m)
    {
        if (!hand.isTracked ||
            !hand.GetJoint(XRHandJointID.ThumbTip).TryGetPose(out Pose pulgar) ||
            !hand.GetJoint(XRHandJointID.IndexTip).TryGetPose(out Pose indice) ||
            !hand.GetJoint(XRHandJointID.Palm).TryGetPose(out Pose palma))
        {
            Mostrar(m, false);
            if (m.agarrado != null) Soltar(m);
            m.pellizcando = false;
            return;
        }

        // Las poses vienen en espacio de tracking: pasarlas al mundo
        if (origenTracking != null)
        {
            pulgar.position = origenTracking.TransformPoint(pulgar.position);
            indice.position = origenTracking.TransformPoint(indice.position);
            palma.position = origenTracking.TransformPoint(palma.position);
            palma.rotation = origenTracking.rotation * palma.rotation;
        }

        var punto = (pulgar.position + indice.position) * 0.5f;
        float distancia = Vector3.Distance(pulgar.position, indice.position);
        Aplicar(m, new Pose(punto, palma.rotation), distancia < DistPellizco, distancia > DistSoltar);
    }

    // Lógica común: manoPose en coordenadas de mundo, cerrar/abrir = empezar/terminar pellizco
    void Aplicar(Mano m, Pose manoPose, bool cerrar, bool abrir)
    {
        var punto = manoPose.position;

        // Velocidad suavizada para poder lanzar
        if (Time.deltaTime > 0f)
            m.velocidad = Vector3.Lerp(m.velocidad, (punto - m.posAnterior) / Time.deltaTime, 0.5f);
        m.posAnterior = punto;

        var cerca = m.agarrado == null ? BuscarCercano(punto) : null;
        if (m.marcador != null)
        {
            Mostrar(m, true);
            m.marcador.position = punto;
            var r = m.marcador.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = (cerca != null || m.agarrado != null) ? matCerca : matLibre;
        }

        if (!m.pellizcando && cerrar)
        {
            m.pellizcando = true;
            if (cerca != null && !EstaAgarrado(cerca))
            {
                m.agarrado = cerca;
                cerca.isKinematic = true;
                var inv = Quaternion.Inverse(manoPose.rotation);
                m.offset = new Pose(inv * (cerca.position - manoPose.position), inv * cerca.rotation);
            }
        }
        else if (m.pellizcando && abrir)
        {
            m.pellizcando = false;
            if (m.agarrado != null) Soltar(m);
        }

        if (m.agarrado != null)
        {
            m.agarrado.transform.SetPositionAndRotation(
                manoPose.position + manoPose.rotation * m.offset.position,
                manoPose.rotation * m.offset.rotation);
        }
    }

    Rigidbody BuscarCercano(Vector3 punto)
    {
        int n = Physics.OverlapSphereNonAlloc(punto, radioAgarre, cercanos);
        Rigidbody mejor = null; float mejorD = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var rb = cercanos[i].attachedRigidbody;
            if (rb == null) continue;
            float d = Vector3.Distance(punto, cercanos[i].ClosestPoint(punto));
            if (d < mejorD) { mejorD = d; mejor = rb; }
        }
        return mejor;
    }

    bool EstaAgarrado(Rigidbody rb) => izquierda.agarrado == rb || derecha.agarrado == rb;

    void Soltar(Mano m)
    {
        var rb = m.agarrado;
        m.agarrado = null;
        PonerSoporteDebajo(rb.position);
        rb.isKinematic = false;
        rb.linearVelocity = Vector3.ClampMagnitude(m.velocidad, 5f);
        rb.angularVelocity = Random.insideUnitSphere * 5f; // que ruede como un dado
    }

    // Sin internet no hay planos con collider, así que usamos el sensor de profundidad
    // para encontrar la mesa (o lo que haya) debajo y ponemos ahí una superficie física invisible.
    void PonerSoporteDebajo(Vector3 desde)
    {
        if (raycaster == null || !raycaster.enabled) return;
        if (!raycaster.Raycast(new Ray(desde, Vector3.down), hits, TrackableType.Depth) || hits.Count == 0) return;
        var h = hits[0];
        var normal = h.pose.up;
        if (Vector3.Dot(normal, Vector3.up) < 0f) normal = -normal;
        if (Vector3.Dot(normal, Vector3.up) < 0.8f) return; // solo superficies horizontales
        CrearSoporte(h.pose.position, Vector3.up, 0.5f);
    }

    void CrearSoporte(Vector3 superficie, Vector3 normal, float ancho)
    {
        var go = new GameObject("Soporte invisible") { layer = CapaSoporte };
        go.transform.SetPositionAndRotation(superficie - normal * 0.05f, Quaternion.FromToRotation(Vector3.up, normal));
        go.AddComponent<BoxCollider>().size = new Vector3(ancho, 0.1f, ancho);
    }

    static void Mostrar(Mano m, bool visible)
    {
        if (m.marcador != null && m.marcador.gameObject.activeSelf != visible) m.marcador.gameObject.SetActive(visible);
    }

    static Material CrearMaterial(Color c)
    {
        var m = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        m.color = c;
        return m;
    }
}
