using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

// Menú de control en la mano IZQUIERDA: gira la palma hacia tu cara y aparece.
// Púlsalo tocando los botones con el índice de la mano DERECHA (sin controles).
public class MenuMuneca : MonoBehaviour
{
    public ControlesApp controles;
    public Transform origenTracking;          // "Camera Offset" del XR Origin
    public Material materialBoton;            // URP Unlit (el color se cambia por código)
    public float separacionPalma = 0.07f;     // distancia del menú a la palma
    public Color colorBoton = new Color(0.12f, 0.16f, 0.24f);
    public Color colorPulsado = new Color(0.1f, 0.6f, 1f);

    const float AnchoBoton = 0.075f, AltoBoton = 0.028f, Hueco = 0.006f;

    class Boton
    {
        public Transform raiz;
        public Renderer fondo;
        public TextMesh texto;
        public System.Action accion;
        public System.Func<string> etiqueta;
        public bool dentro;
        public float pulsadoHasta;
    }

    readonly List<Boton> botones = new List<Boton>();
    readonly List<XRHandSubsystem> subsistemas = new List<XRHandSubsystem>();
    XRHandSubsystem manos;
    Transform contenido;
    bool visible;
    MaterialPropertyBlock bloque;

    void Awake()
    {
        bloque = new MaterialPropertyBlock();
        if (controles == null) controles = FindAnyObjectByType<ControlesApp>();
        Construir();
        contenido.gameObject.SetActive(false);
    }

    // Crea los botones (también desde el editor con Quest AR > Configurar, para verlos en la escena)
    public void Construir()
    {
        if (bloque == null) bloque = new MaterialPropertyBlock();
        contenido = transform.Find("Botones");
        if (contenido == null)
        {
            contenido = new GameObject("Botones").transform;
            contenido.SetParent(transform, false);
        }

        var definiciones = new (string nombre, System.Func<string> etiqueta, System.Action accion)[]
        {
            ("Oclusion",   () => "Oclusión: " + SiNo(controles != null && controles.oclusionActiva), () => controles.AlternarOclusion()),
            ("Escena",     () => "Ver cuarto: " + SiNo(controles != null && controles.escenaVisible), () => controles.AlternarEscena()),
            ("Gravedad",   () => "Gravedad: " + SiNo(controles == null || controles.gravedad),       () => controles.AlternarGravedad()),
            ("Tamano",     () => "Tamaño dado: " + (controles != null ? controles.NombreTamano : "S"), () => controles.CambiarTamano()),
            ("Color",      () => "Color cubos",                                                        () => controles.CambiarColor()),
            ("Borrar",     () => "Borrar todo",                                                        () => controles.BorrarTodo()),
        };

        botones.Clear();
        for (int i = 0; i < definiciones.Length; i++)
        {
            var (nombre, etiqueta, accion) = definiciones[i];
            int col = i % 2, fila = i / 2;
            var pos = new Vector3((col - 0.5f) * (AnchoBoton + Hueco), (1 - fila) * (AltoBoton + Hueco), 0f);
            var b = new Boton { accion = accion, etiqueta = etiqueta };

            b.raiz = contenido.Find(nombre);
            if (b.raiz == null)
            {
                b.raiz = new GameObject(nombre).transform;
                b.raiz.SetParent(contenido, false);

                var fondo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                fondo.name = "Fondo";
                DestroyImmediate(fondo.GetComponent<Collider>()); // no estorba al agarre ni al rayo
                fondo.transform.SetParent(b.raiz, false);
                fondo.transform.localScale = new Vector3(AnchoBoton, AltoBoton, 0.006f);

                var t = new GameObject("Texto").AddComponent<TextMesh>();
                t.transform.SetParent(b.raiz, false);
                t.transform.localPosition = new Vector3(0f, 0f, -0.0035f);
                t.anchor = TextAnchor.MiddleCenter;
                t.alignment = TextAlignment.Center;
                t.fontSize = 60;
                t.characterSize = 0.0013f;
                t.color = Color.white;
            }
            b.raiz.localPosition = pos;
            b.fondo = b.raiz.Find("Fondo").GetComponent<Renderer>();
            b.texto = b.raiz.Find("Texto").GetComponent<TextMesh>();
            PrepararMateriales(b);
            b.texto.text = etiqueta();
            botones.Add(b);
        }
    }

    void PrepararMateriales(Boton b)
    {
        var fuente = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        b.texto.font = fuente;
        b.texto.GetComponent<MeshRenderer>().sharedMaterial = fuente.material;
        if (materialBoton != null) b.fondo.sharedMaterial = materialBoton;
        else if (b.fondo.sharedMaterial == null || b.fondo.sharedMaterial.shader.name != "Universal Render Pipeline/Unlit")
            b.fondo.sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        b.fondo.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Pintar(b, colorBoton);
    }

    void Update()
    {
        if (manos == null || !manos.running)
        {
            SubsystemManager.GetSubsystems(subsistemas);
            manos = subsistemas.Count > 0 ? subsistemas[0] : null;
        }
        var cam = Camera.main;
        if (manos == null || !manos.running || cam == null || !Pose(manos.leftHand, XRHandJointID.Palm, out Pose palma))
        {
            Mostrar(false);
            return;
        }

        // Normal de la palma (en OpenXR el eje Y apunta al dorso de la mano)
        var normalPalma = -(palma.rotation * Vector3.up);
        var haciaCara = (cam.transform.position - palma.position).normalized;
        float mira = Vector3.Dot(normalPalma, haciaCara);
        Mostrar(visible ? mira > 0.35f : mira > 0.6f); // histéresis para que no parpadee
        if (!visible) return;

        // Flota junto a la palma, mirando a tu cara
        var destino = palma.position + normalPalma * separacionPalma + Vector3.up * 0.05f;
        transform.position = Vector3.Lerp(transform.position, destino, 0.5f);
        transform.rotation = Quaternion.Slerp(transform.rotation,
            Quaternion.LookRotation(transform.position - cam.transform.position, Vector3.up), 0.5f);

        // Pulsar con la punta del índice derecho
        bool hayDedo = Pose(manos.rightHand, XRHandJointID.IndexTip, out Pose dedo);
        foreach (var b in botones)
        {
            bool dentro = false;
            if (hayDedo)
            {
                var local = b.raiz.InverseTransformPoint(dedo.position);
                dentro = Mathf.Abs(local.x) < AnchoBoton / 2f && Mathf.Abs(local.y) < AltoBoton / 2f && Mathf.Abs(local.z) < 0.02f;
            }
            if (dentro && !b.dentro)
            {
                b.pulsadoHasta = Time.time + 0.25f;
                b.accion?.Invoke();
                Debug.Log("[QuestAR] Menú: " + b.raiz.name);
            }
            b.dentro = dentro;
            Pintar(b, Time.time < b.pulsadoHasta || dentro ? colorPulsado : colorBoton);
            b.texto.text = b.etiqueta();
        }
    }

    bool Pose(XRHand mano, XRHandJointID id, out Pose pose)
    {
        pose = default;
        if (!mano.isTracked || !mano.GetJoint(id).TryGetPose(out pose)) return false;
        if (origenTracking != null)
        {
            pose.position = origenTracking.TransformPoint(pose.position);
            pose.rotation = origenTracking.rotation * pose.rotation;
        }
        return true;
    }

    void Mostrar(bool v)
    {
        if (v == visible) return;
        visible = v;
        contenido.gameObject.SetActive(v);
        if (!v) foreach (var b in botones) b.dentro = false;
    }

    void Pintar(Boton b, Color c)
    {
        b.fondo.GetPropertyBlock(bloque);
        bloque.SetColor("_BaseColor", c);
        b.fondo.SetPropertyBlock(bloque);
    }

    static string SiNo(bool v) => v ? "SÍ" : "NO";
}
