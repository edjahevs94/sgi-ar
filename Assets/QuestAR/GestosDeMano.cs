using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.Gestures;

// Gestos de mano como COMANDOS (XR Hands Gestures, poses del ejemplo oficial de Unity):
//   👍 Pulgar arriba  -> invoca un dado nuevo delante de ti
//   👎 Pulgar abajo   -> borra el último objeto creado
//   🤙 Shaka          -> trae el dado original delante de ti
// Mantén el gesto ~0.4 s para que se active (evita activaciones por accidente).
public class GestosDeMano : MonoBehaviour
{
    [Header("Manos (componente XRHandTrackingEvents de cada mano)")]
    public XRHandTrackingEvents manoIzquierda;
    public XRHandTrackingEvents manoDerecha;

    [Header("Gestos (assets de XR Hands > Gestures)")]
    public XRHandPose pulgarArriba;
    public XRHandPose pulgarAbajo;
    public XRHandPose shaka;

    [Header("Ajustes")]
    public ControlesApp controles;
    public float tiempoMantener = 0.4f;
    public float esperaEntreGestos = 1f;

    class Detector
    {
        public XRHandPose pose;
        public System.Action accion;
        public string nombre;
        public float desde = -1f;     // momento en que empezó a detectarse
        public bool disparado;
    }

    Detector[] izq, der;
    float ultimoDisparo = -10f;

    void Awake()
    {
        if (controles == null) controles = FindAnyObjectByType<ControlesApp>();
        izq = CrearDetectores();
        der = CrearDetectores();
    }

    Detector[] CrearDetectores() => new[]
    {
        new Detector { pose = pulgarArriba, nombre = "pulgar arriba", accion = () => controles.InvocarDado() },
        new Detector { pose = pulgarAbajo,  nombre = "pulgar abajo",  accion = () => controles.BorrarUltimo() },
        new Detector { pose = shaka,        nombre = "shaka",         accion = () => controles.TraerDado() },
    };

    void OnEnable()
    {
        if (manoIzquierda != null) manoIzquierda.jointsUpdated.AddListener(ActualizarIzquierda);
        if (manoDerecha != null) manoDerecha.jointsUpdated.AddListener(ActualizarDerecha);
    }

    void OnDisable()
    {
        if (manoIzquierda != null) manoIzquierda.jointsUpdated.RemoveListener(ActualizarIzquierda);
        if (manoDerecha != null) manoDerecha.jointsUpdated.RemoveListener(ActualizarDerecha);
    }

    void ActualizarIzquierda(XRHandJointsUpdatedEventArgs e) => Revisar(e, izq, manoIzquierda);
    void ActualizarDerecha(XRHandJointsUpdatedEventArgs e) => Revisar(e, der, manoDerecha);

    void Revisar(XRHandJointsUpdatedEventArgs e, Detector[] detectores, XRHandTrackingEvents mano)
    {
        if (controles == null) return;
        foreach (var d in detectores)
        {
            bool detectado = d.pose != null && mano.handIsTracked && d.pose.CheckConditions(e);
            if (!detectado) { d.desde = -1f; d.disparado = false; continue; }
            if (d.desde < 0f) d.desde = Time.time;

            if (!d.disparado && Time.time - d.desde >= tiempoMantener && Time.time - ultimoDisparo >= esperaEntreGestos)
            {
                d.disparado = true; // no se repite hasta que sueltes el gesto
                ultimoDisparo = Time.time;
                Debug.Log($"[QuestAR] Gesto: {d.nombre} ({mano.handedness})");
                d.accion();
            }
        }
    }
}
