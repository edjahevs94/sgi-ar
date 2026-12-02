using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

// Estado y acciones de la app que el usuario puede cambiar en tiempo real.
// Lo usan el menú de la muñeca (MenuMuneca) y los gestos de las manos (GestosDeMano).
public class ControlesApp : MonoBehaviour
{
    [Header("Referencias de la escena")]
    public AROcclusionManager gestorOclusion;   // en la Main Camera
    public ARShaderOcclusion oclusionShader;    // en la Main Camera: pasa la profundidad a los materiales "QuestAR/Ocluible"
    public ARMeshManager malla;                 // Global Mesh de Meta
    public ARPlaneManager planos;
    public AgarrarConManos agarrar;             // de aquí sale el dado original

    [Header("Opciones")]
    public bool oclusionActiva = true;
    public bool escenaVisible = true;           // dibujar la malla/planos del cuarto (los colliders siguen activos)
    public bool gravedad = true;
    public float[] tamanos = { 1f, 1.8f, 3f };
    public Color[] colores = { new Color(1f, 0.45f, 0.1f), new Color(0.2f, 0.6f, 1f), new Color(0.3f, 0.9f, 0.3f), new Color(0.9f, 0.2f, 0.6f) };
    public int maximoObjetos = 30;

    public int IndiceTamano { get; private set; }
    public int IndiceColor { get; private set; }
    public Color ColorActual => colores[IndiceColor];
    public string NombreTamano => IndiceTamano == 0 ? "S" : IndiceTamano == 1 ? "M" : "L";

    public static ControlesApp Instancia { get; private set; }

    readonly List<GameObject> creados = new List<GameObject>();   // cubos y dados invocados, en orden
    readonly List<Rigidbody> dados = new List<Rigidbody>();
    Vector3 escalaDado;
    MaterialPropertyBlock bloque;
    static readonly int IdColor = Shader.PropertyToID("_BaseColor");

    void Awake()
    {
        Instancia = this;
        bloque = new MaterialPropertyBlock();
        if (agarrar != null && agarrar.dado != null)
        {
            escalaDado = agarrar.dado.transform.localScale;
            dados.Add(agarrar.dado);
        }
        if (malla != null) malla.meshesChanged += _ => AplicarVisibilidadEscena();
        if (planos != null) planos.trackablesChanged.AddListener(_ => AplicarVisibilidadEscena());
        Physics.gravity = gravedad ? new Vector3(0f, -9.81f, 0f) : Vector3.zero;
    }

    // La llama ColocarCubo cuando el usuario da el permiso USE_SCENE (la profundidad lo necesita)
    public void ActivarOclusion()
    {
        if (gestorOclusion != null) gestorOclusion.enabled = true;
        if (oclusionShader != null) oclusionShader.enabled = oclusionActiva;
        Debug.Log("[QuestAR] Oclusión con profundidad del entorno " + (oclusionActiva ? "activada" : "lista (apagada)"));
    }

    // ---------- Acciones del menú ----------
    public void AlternarOclusion()
    {
        oclusionActiva = !oclusionActiva;
        if (oclusionShader != null) oclusionShader.enabled = oclusionActiva && gestorOclusion != null && gestorOclusion.enabled;
    }

    public void AlternarEscena()
    {
        escenaVisible = !escenaVisible;
        AplicarVisibilidadEscena();
    }

    public void AlternarGravedad()
    {
        gravedad = !gravedad;
        Physics.gravity = gravedad ? new Vector3(0f, -9.81f, 0f) : Vector3.zero;
        foreach (var rb in FindObjectsByType<Rigidbody>(FindObjectsSortMode.None))
            if (!rb.isKinematic) rb.WakeUp();
    }

    public void CambiarTamano()
    {
        IndiceTamano = (IndiceTamano + 1) % tamanos.Length;
        foreach (var d in dados)
            if (d != null) d.transform.localScale = escalaDado * tamanos[IndiceTamano];
    }

    public void CambiarColor()
    {
        IndiceColor = (IndiceColor + 1) % colores.Length;
        foreach (var go in creados)
            if (go != null && !EsDado(go)) Pintar(go, ColorActual);
    }

    public void BorrarTodo()
    {
        foreach (var go in creados) if (go != null) Destroy(go);
        creados.Clear();
        dados.RemoveAll(d => d == null || (agarrar != null && d != agarrar.dado));
    }

    // ---------- Acciones de los gestos ----------
    // Invoca un dado nuevo que flota delante de ti hasta que lo agarres
    public void InvocarDado()
    {
        if (agarrar == null || agarrar.dado == null) return;
        var nuevo = Instantiate(agarrar.dado.gameObject);
        nuevo.name = "Dado invocado";
        var rb = nuevo.GetComponent<Rigidbody>();
        rb.isKinematic = true;
        nuevo.transform.SetPositionAndRotation(PuntoDelante(0.35f), Random.rotation);
        nuevo.transform.localScale = escalaDado * tamanos[IndiceTamano];
        dados.Add(rb);
        Registrar(nuevo);
    }

    public void BorrarUltimo()
    {
        for (int i = creados.Count - 1; i >= 0; i--)
        {
            var go = creados[i];
            creados.RemoveAt(i);
            if (go != null) { Destroy(go); return; }
        }
    }

    // Trae el dado original delante de ti (por si se perdió)
    public void TraerDado()
    {
        if (agarrar == null || agarrar.dado == null) return;
        agarrar.dado.isKinematic = true;
        agarrar.dado.transform.SetPositionAndRotation(PuntoDelante(0.35f), Quaternion.identity);
    }

    // ---------- Para ColocarCubo ----------
    public void Registrar(GameObject go)
    {
        creados.Add(go);
        if (!EsDado(go)) Pintar(go, ColorActual);
        while (creados.Count > maximoObjetos) { if (creados[0] != null) Destroy(creados[0]); creados.RemoveAt(0); }
    }

    // ---------- Internos ----------
    bool EsDado(GameObject go) { var rb = go.GetComponent<Rigidbody>(); return rb != null && dados.Contains(rb); }

    void Pintar(GameObject go, Color c)
    {
        foreach (var r in go.GetComponentsInChildren<Renderer>())
        {
            r.GetPropertyBlock(bloque);
            bloque.SetColor(IdColor, c);
            r.SetPropertyBlock(bloque);
        }
    }

    void AplicarVisibilidadEscena()
    {
        if (malla != null)
            foreach (var m in malla.meshes)
                if (m != null && m.TryGetComponent(out MeshRenderer r)) r.enabled = escenaVisible;
        if (planos != null)
            foreach (var p in planos.trackables)
                if (p.TryGetComponent(out MeshRenderer r)) r.enabled = escenaVisible;
    }

    static Vector3 PuntoDelante(float distancia)
    {
        var cam = Camera.main.transform;
        var adelante = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
        if (adelante.sqrMagnitude < 0.01f) adelante = Vector3.forward;
        return cam.position + adelante * distancia - Vector3.up * 0.1f;
    }
}
