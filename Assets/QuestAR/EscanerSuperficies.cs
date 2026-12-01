using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

// Dibuja una MALLA del cuarto real usando el sensor de profundidad del Quest (funciona sin internet).
// Cada cuadro lanza rayos hacia donde miras; donde chocan con algo real se agrega un cuadrito
// orientado según la superficie. Mientras más miras alrededor, más se completa la malla.
// La malla también tiene collider, así el dado y los cubos se apoyan en mesas y paredes.
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider))]
public class EscanerSuperficies : MonoBehaviour
{
    [Header("Escaneo")]
    public float tamanoCelda = 0.05f;     // tamaño de cada cuadrito (5 cm)
    public int rayosPorCuadro = 12;
    public float distanciaMaxima = 4f;
    public float anguloVertical = 30f;    // apertura del cono de rayos
    public float anguloHorizontal = 40f;
    public int maximoCeldas = 4000;

    [Header("Colores")]
    public Color colorPiso = new Color(0.1f, 0.9f, 1f, 0.35f);   // superficies horizontales (piso, mesas)
    public Color colorPared = new Color(0.8f, 0.3f, 1f, 0.35f);  // superficies verticales (paredes)
    public Color colorTecho = new Color(1f, 0.8f, 0.2f, 0.35f);  // superficies hacia abajo (techo)

    [Header("Física")]
    public bool conColisiones = true;
    public float segundosEntreColliders = 0.5f;

    readonly Dictionary<Vector3Int, int> celdas = new Dictionary<Vector3Int, int>();
    readonly List<Vector3> vertices = new List<Vector3>();
    readonly List<Color> colores = new List<Color>();
    readonly List<int> triangulos = new List<int>();
    readonly List<ARRaycastHit> hits = new List<ARRaycastHit>();

    ARRaycastManager raycaster;
    Mesh malla;
    MeshCollider colisionador;
    bool cambio, cambioCollider;
    float siguienteCollider;

    public int CantidadCeldas => celdas.Count;

    void Awake()
    {
        malla = new Mesh { name = "Malla del cuarto" };
        malla.MarkDynamic();
        GetComponent<MeshFilter>().sharedMesh = malla;
        colisionador = GetComponent<MeshCollider>();
        // La malla se construye en coordenadas de mundo
        transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        transform.localScale = Vector3.one;
    }

    void Update()
    {
        if (raycaster == null) raycaster = FindAnyObjectByType<ARRaycastManager>();
        var cam = Camera.main;
        if (raycaster == null || !raycaster.enabled || cam == null) return;

        if (celdas.Count < maximoCeldas)
        {
            var origen = cam.transform.position;
            for (int i = 0; i < rayosPorCuadro; i++)
            {
                var giro = Quaternion.Euler(Random.Range(-anguloVertical, anguloVertical),
                                            Random.Range(-anguloHorizontal, anguloHorizontal), 0f);
                var dir = cam.transform.rotation * giro * Vector3.forward;
                if (!raycaster.Raycast(new Ray(origen, dir), hits, TrackableType.Depth) || hits.Count == 0) continue;

                var p = hits[0].pose;
                if (Vector3.Distance(origen, p.position) > distanciaMaxima) continue;
                var normal = p.up;
                if (Vector3.Dot(normal, -dir) < 0f) normal = -normal; // que mire hacia ti
                Agregar(p.position, normal);
            }
        }

        if (cambio)
        {
            cambio = false;
            malla.SetVertices(vertices);
            malla.SetColors(colores);
            malla.SetTriangles(triangulos, 0);
            malla.RecalculateBounds();
        }

        if (conColisiones && cambioCollider && Time.time >= siguienteCollider)
        {
            cambioCollider = false;
            siguienteCollider = Time.time + segundosEntreColliders;
            colisionador.sharedMesh = null;      // forzar que reconstruya
            colisionador.sharedMesh = malla;
        }
    }

    void Agregar(Vector3 punto, Vector3 normal)
    {
        var clave = Vector3Int.FloorToInt(punto / tamanoCelda);
        if (celdas.ContainsKey(clave)) return;
        celdas[clave] = vertices.Count;

        // Ajustar la normal a horizontal/vertical si está cerca (la malla se ve más ordenada)
        float arriba = Vector3.Dot(normal, Vector3.up);
        Color color;
        if (arriba > 0.8f) { normal = Vector3.up; color = colorPiso; }
        else if (arriba < -0.8f) { normal = Vector3.down; color = colorTecho; }
        else color = colorPared;

        var rot = Quaternion.FromToRotation(Vector3.forward, normal);
        float m = tamanoCelda * 0.45f; // un pequeño espacio entre cuadritos para que se vea la "malla"
        int b = vertices.Count;
        vertices.Add(punto + rot * new Vector3(-m, -m, 0));
        vertices.Add(punto + rot * new Vector3(-m, m, 0));
        vertices.Add(punto + rot * new Vector3(m, m, 0));
        vertices.Add(punto + rot * new Vector3(m, -m, 0));
        for (int i = 0; i < 4; i++) colores.Add(color);
        // dos caras para que se vea desde ambos lados y el collider funcione desde arriba
        triangulos.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3, b, b + 2, b + 1, b, b + 3, b + 2 });
        cambio = cambioCollider = true;
    }

    // Borra la malla escaneada (por ejemplo si cambias de cuarto)
    public void Borrar()
    {
        celdas.Clear(); vertices.Clear(); colores.Clear(); triangulos.Clear();
        malla.Clear();
        colisionador.sharedMesh = null;
    }
}
