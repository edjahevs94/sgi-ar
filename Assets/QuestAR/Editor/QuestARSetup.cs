using System.IO;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Hands.OpenXR;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.CompositionLayers;
using UnityEngine.XR.OpenXR.Features.Interactions;
using UnityEngine.XR.OpenXR.Features.Meta;
using UnityEngine.XR.OpenXR.Features.MetaQuestSupport;

// Menú "Quest AR" en la barra superior de Unity.
public static class QuestARSetup
{
    const string Carpeta = "Assets/QuestAR";
    const string RutaEscena = Carpeta + "/QuestAR.unity";
    const string RutaApk = "Builds/QuestAR.apk";

    [MenuItem("Quest AR/1. Configurar proyecto y escena", priority = 1)]
    public static void Configurar()
    {
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);

        ConfigurarPlayer();
        ConfigurarXR(BuildTargetGroup.Android);
        ConfigurarXR(BuildTargetGroup.Standalone); // para darle a Play y verlo en las gafas con Quest Link (Windows)
        ConfigurarURP();
        if (!File.Exists(RutaEscena)) CrearEscena();
        ConvertirMaterialesDado();
        AgregarDado();
        QuitarMallaCuarto();
        AgregarManos();
        AgregarMallaGlobal();
        AgregarControles();

        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(RutaEscena, true) };
        AssetDatabase.SaveAssets();
        Debug.Log("[Quest AR] Proyecto configurado para Meta Quest 3.");
    }

    [MenuItem("Quest AR/2. Compilar APK", priority = 2)]
    public static void CompilarApk() => Compilar(BuildOptions.None);

    [MenuItem("Quest AR/3. Compilar e instalar en el Quest (USB)", priority = 3)]
    public static void CompilarEInstalar() => Compilar(BuildOptions.AutoRunPlayer);

    static void Compilar(BuildOptions opciones)
    {
        Configurar();
        Directory.CreateDirectory("Builds");
        var r = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { RutaEscena },
            locationPathName = RutaApk,
            target = BuildTarget.Android,
            targetGroup = BuildTargetGroup.Android,
            options = opciones,
        });
        if (r.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded)
        {
            Debug.Log("[Quest AR] APK listo: " + Path.GetFullPath(RutaApk));
            EditorUtility.RevealInFinder(RutaApk);
        }
        else
            Debug.LogError("[Quest AR] La compilación falló: " + r.summary.result + " (revisa la consola)");
    }

    // ---------- Player Settings ----------
    static void ConfigurarPlayer()
    {
        var android = NamedBuildTarget.Android;
        PlayerSettings.productName = "Quest AR";
        PlayerSettings.SetApplicationIdentifier(android, "com.miapp.cuartoar");
        PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32;
        PlayerSettings.colorSpace = ColorSpace.Linear;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
    }

    // ---------- XR: OpenXR + Meta Quest ----------
    static void ConfigurarXR(BuildTargetGroup grupo)
    {
        if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out XRGeneralSettingsPerBuildTarget porTarget))
        {
            var guids = AssetDatabase.FindAssets("t:XRGeneralSettingsPerBuildTarget");
            if (guids.Length > 0)
                porTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(AssetDatabase.GUIDToAssetPath(guids[0]));
            if (porTarget == null)
            {
                Directory.CreateDirectory("Assets/XR");
                porTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(porTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
            }
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, porTarget, true);
        }
        if (!porTarget.HasManagerSettingsForBuildTarget(grupo))
            porTarget.CreateDefaultManagerSettingsForBuildTarget(grupo);

        var general = porTarget.SettingsForBuildTarget(grupo);
        general.InitManagerOnStart = true;
        XRPackageMetadataStore.AssignLoader(general.Manager, typeof(OpenXRLoader).FullName, grupo);

        FeatureHelpers.RefreshFeatures(grupo);
        var openxr = OpenXRSettings.GetSettingsForBuildTargetGroup(grupo);
        if (grupo == BuildTargetGroup.Android)
        {
            Activar<MetaQuestFeature>(openxr);
            Activar<MetaQuestTouchPlusControllerProfile>(openxr);
        }
        Activar<ARSessionFeature>(openxr);
        Activar<OpenXRCompositionLayersFeature>(openxr); // obligatorio: el passthrough es una composition layer
        Activar<ARCameraFeature>(openxr);   // passthrough (ver el cuarto real)
        Activar<ARPlaneFeature>(openxr);    // detectar piso/mesas/paredes (necesita cuarto guardado + internet)
        Activar<ARRaycastFeature>(openxr);  // raycast con sensor de profundidad (funciona sin internet)
        Activar<ARMeshFeature>(openxr);     // Global Mesh: la malla 3D del cuarto del Space Setup
        Activar<AROcclusionFeature>(openxr); // oclusión: objetos virtuales detrás de objetos reales
        Activar<HandTracking>(openxr);      // seguimiento de manos (agarrar el dado sin controles)
        Activar<OculusTouchControllerProfile>(openxr);
        EditorUtility.SetDirty(openxr);
        EditorUtility.SetDirty(porTarget);
    }

    static void Activar<T>(OpenXRSettings s) where T : OpenXRFeature
    {
        var f = s.GetFeature<T>();
        if (f == null) { Debug.LogWarning("[Quest AR] No se encontró la feature " + typeof(T).Name); return; }
        f.enabled = true;
        EditorUtility.SetDirty(f);
    }

    // ---------- URP: ajustes que pide Meta para que el fondo transparente deje ver el passthrough ----------
    // Si URP usa una textura intermedia (render scale != 1, post-processing, depth/opaque texture)
    // se pierde el alpha del fondo y el passthrough se ve negro.
    static void ConfigurarURP()
    {
        foreach (var guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset"))
        {
            var a = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(guid));
            if (a == null) continue;
            var so = new SerializedObject(a);
            Poner(so, "m_SupportsHDR", false);
            Poner(so, "m_SupportsTerrainHoles", false);
            Poner(so, "m_RequireDepthTexture", false);
            Poner(so, "m_RequireOpaqueTexture", false);
            var escala = so.FindProperty("m_RenderScale");
            if (escala != null) escala.floatValue = 1f;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(a);
        }

        foreach (var guid in AssetDatabase.FindAssets("t:UniversalRendererData"))
        {
            var r = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guid));
            if (r == null) continue;
            var so = new SerializedObject(r);
            var post = so.FindProperty("postProcessData");      // null = Post-processing desactivado
            if (post != null) post.objectReferenceValue = null;
            var inter = so.FindProperty("m_IntermediateTextureMode");
            if (inter != null) inter.intValue = (int)IntermediateTextureMode.Auto;
            so.ApplyModifiedPropertiesWithoutUndo();
            foreach (var f in r.rendererFeatures)              // SSAO, etc. fuerzan textura intermedia
                if (f != null) f.SetActive(false);
            EditorUtility.SetDirty(r);
        }
    }

    static void Poner(SerializedObject so, string campo, bool valor)
    {
        var p = so.FindProperty(campo);
        if (p != null) p.boolValue = valor;
    }

    // ---------- Escena ----------
    static void CrearEscena()
    {
        var escena = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // Luz
        var luz = new GameObject("Luz").AddComponent<Light>();
        luz.type = LightType.Directional;
        luz.transform.rotation = Quaternion.Euler(50, -30, 0);

        // AR Session
        new GameObject("AR Session").AddComponent<ARSession>();

        // XR Origin -> Camera Offset -> Main Camera
        var origenGO = new GameObject("XR Origin");
        var origen = origenGO.AddComponent<XROrigin>();
        var offset = new GameObject("Camera Offset");
        offset.transform.SetParent(origenGO.transform, false);

        var camGO = new GameObject("Main Camera") { tag = "MainCamera" };
        camGO.transform.SetParent(offset.transform, false);
        var cam = camGO.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0, 0, 0, 0);
        cam.nearClipPlane = 0.05f;
        camGO.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
        camGO.AddComponent<ARCameraManager>();
        camGO.AddComponent<PoseCabeza>();

        origen.Origin = origenGO;
        origen.CameraFloorOffsetObject = offset;
        origen.Camera = cam;
        origen.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;

        // Superficies
        var planos = origenGO.AddComponent<ARPlaneManager>();
        planos.planePrefab = CrearPrefabPlano();
        planos.requestedDetectionMode = PlaneDetectionMode.Horizontal | PlaneDetectionMode.Vertical;
        planos.enabled = false; // se activa cuando el usuario da permiso

        // Interacción
        var inter = new GameObject("Colocar Cubo").AddComponent<ColocarCubo>();
        inter.cuboPrefab = CrearPrefabCubo();
        inter.origenTracking = offset.transform;
        inter.detectorDeSuperficies = planos;

        EditorSceneManager.SaveScene(escena, RutaEscena);
    }

    static GameObject CrearPrefabPlano()
    {
        var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        mat.SetFloat("_Surface", 1); // transparente
        mat.SetFloat("_Blend", 0);
        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_ZWrite", 0);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = (int)RenderQueue.Transparent;
        mat.SetColor("_BaseColor", new Color(0.2f, 0.8f, 1f, 0.15f));
        AssetDatabase.CreateAsset(mat, Carpeta + "/Plano.mat");

        var go = new GameObject("Plano AR");
        go.AddComponent<ARPlane>();
        go.AddComponent<MeshFilter>();
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        go.AddComponent<MeshCollider>();
        go.AddComponent<ARPlaneMeshVisualizer>();
        var prefab = PrefabUtility.SaveAsPrefabAsset(go, Carpeta + "/Plano AR.prefab");
        Object.DestroyImmediate(go);
        return prefab;
    }

    static GameObject CrearPrefabCubo()
    {
        var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        mat.SetColor("_BaseColor", new Color(1f, 0.45f, 0.1f));
        AssetDatabase.CreateAsset(mat, Carpeta + "/Cubo.mat");

        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "Cubo";
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        var prefab = PrefabUtility.SaveAsPrefabAsset(go, Carpeta + "/Cubo.prefab");
        Object.DestroyImmediate(go);
        return prefab;
    }

    // ---------- Dado que se agarra con las manos ----------
    const string RutaDado = "Assets/Dice_6/Prefabs/Dice_d6_Plastic Glossy Pure red.prefab";

    // Crea en la escena (si faltan) el dado, el piso invisible y las bolitas de los dedos,
    // para que puedas verlos y editarlos en Hierarchy/Inspector.
    static void AgregarDado()
    {
        var escena = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (escena.path != RutaEscena)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            escena = EditorSceneManager.OpenScene(RutaEscena, OpenSceneMode.Single);
        }
        var origen = Object.FindAnyObjectByType<XROrigin>();

        var agarrar = Object.FindAnyObjectByType<AgarrarConManos>();
        if (agarrar == null) agarrar = new GameObject("Agarrar con manos").AddComponent<AgarrarConManos>();
        if (agarrar.origenTracking == null && origen != null && origen.CameraFloorOffsetObject != null)
            agarrar.origenTracking = origen.CameraFloorOffsetObject.transform;

        // Dado: instancia del prefab (sigue enlazado al asset), escalado a 6 cm, 50 cm delante a altura de mesa
        if (agarrar.dado == null)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RutaDado);
            if (prefab == null) Debug.LogWarning("[Quest AR] No se encontró el dado en " + RutaDado);
            else
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, escena);
                go.name = "Dado";
                var rend = go.GetComponentInChildren<Renderer>();
                float lado = rend != null ? Mathf.Max(rend.bounds.size.x, rend.bounds.size.y, rend.bounds.size.z) : 0f;
                if (lado > 0f) go.transform.localScale *= 0.06f / lado;
                go.transform.position = new Vector3(0f, 1f, 0.5f);
                if (go.GetComponentInChildren<Collider>() == null) go.AddComponent<BoxCollider>();

                var rb = go.GetComponent<Rigidbody>();
                if (rb == null) rb = go.AddComponent<Rigidbody>();
                rb.mass = 0.05f;
                rb.isKinematic = true; // flota hasta que lo agarres
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                agarrar.dado = rb;
            }
        }

        // Piso físico invisible a la altura del piso real (para que el dado no caiga al vacío)
        if (GameObject.Find("Piso invisible") == null)
        {
            var piso = new GameObject("Piso invisible") { layer = 2 }; // Ignore Raycast: el rayo del control no lo toca
            if (origen != null) piso.transform.SetParent(origen.transform, false);
            piso.transform.localPosition = new Vector3(0f, -0.05f, 0f);
            piso.AddComponent<BoxCollider>().size = new Vector3(20f, 0.1f, 20f);
        }

        // Bolitas que muestran dónde está el pellizco de cada mano
        if (agarrar.marcadorIzquierdo == null) agarrar.marcadorIzquierdo = CrearMarcador("Marcador mano izquierda", agarrar.transform);
        if (agarrar.marcadorDerecho == null) agarrar.marcadorDerecho = CrearMarcador("Marcador mano derecha", agarrar.transform);

        EditorUtility.SetDirty(agarrar);
        EditorSceneManager.MarkSceneDirty(escena);
        EditorSceneManager.SaveScene(escena);
    }

    static Transform CrearMarcador(string nombre, Transform padre)
    {
        const string ruta = Carpeta + "/Marcador.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(ruta);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            mat.SetColor("_BaseColor", Color.white);
            AssetDatabase.CreateAsset(mat, ruta);
        }
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = nombre;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = mat;
        go.transform.SetParent(padre, false);
        go.transform.localScale = Vector3.one * 0.012f;
        return go.transform;
    }

    // Los materiales del dado usan el shader "Standard" (se verían rosas en URP): pasarlos a URP Lit
    static void ConvertirMaterialesDado()
    {
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets/Dice_6" }))
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
            if (m == null || m.shader == null || m.shader.name != "Standard") continue;

            var tex = m.GetTexture("_MainTex");
            var color = m.GetColor("_Color");
            float suavidad = m.GetFloat("_Glossiness");
            m.shader = lit;
            m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", suavidad);
            if (m.GetTexture("_BumpMap") != null) m.EnableKeyword("_NORMALMAP");
            if (m.GetTexture("_MetallicGlossMap") != null) m.EnableKeyword("_METALLICSPECGLOSSMAP");
            if (m.GetTexture("_OcclusionMap") != null) m.EnableKeyword("_OCCLUSIONMAP");
            EditorUtility.SetDirty(m);
        }
    }

    // ---------- Limpieza: la malla del cuarto escaneada se quitó del proyecto ----------
    static void QuitarMallaCuarto()
    {
        var escena = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        var go = GameObject.Find("Malla del cuarto");
        if (escena.path != RutaEscena || go == null) return;
        Object.DestroyImmediate(go);
        EditorSceneManager.MarkSceneDirty(escena);
        EditorSceneManager.SaveScene(escena);
    }

    // ---------- Manos de Meta Quest (modelo del ejemplo oficial "HandVisualizer" de XR Hands) ----------
    const string CarpetaManos = "Assets/Samples/XR Hands/1.10.0/HandVisualizer/Prefabs/";

    static void AgregarManos()
    {
        var escena = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (escena.path != RutaEscena || Object.FindAnyObjectByType<UnityEngine.XR.Hands.XRHandSkeletonDriver>() != null) return;

        var origen = Object.FindAnyObjectByType<XROrigin>();
        if (origen == null || origen.CameraFloorOffsetObject == null) { Debug.LogWarning("[Quest AR] No hay XR Origin para las manos."); return; }

        // Material de las manos: gris claro semitransparente, parecido a las manos del menú del Quest
        const string rutaMat = Carpeta + "/Manos.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(rutaMat);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.SetFloat("_Surface", 1);
            mat.SetFloat("_Blend", 0);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0);
            mat.SetFloat("_Smoothness", 0.3f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            mat.SetColor("_BaseColor", new Color(0.85f, 0.87f, 0.9f, 0.6f));
            AssetDatabase.CreateAsset(mat, rutaMat);
        }

        foreach (var nombre in new[] { "Left Hand Tracking", "Right Hand Tracking" })
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CarpetaManos + nombre + ".prefab");
            if (prefab == null) { Debug.LogWarning("[Quest AR] No se encontró " + nombre + " en " + CarpetaManos); continue; }
            // Bajo "Camera Offset": las poses de las manos vienen en el mismo espacio que la cámara
            var mano = (GameObject)PrefabUtility.InstantiatePrefab(prefab, origen.CameraFloorOffsetObject.transform);
            mano.name = nombre == "Left Hand Tracking" ? "Mano izquierda" : "Mano derecha";
            foreach (var r in mano.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        EditorSceneManager.MarkSceneDirty(escena);
        EditorSceneManager.SaveScene(escena);
    }

    // ---------- Global Mesh de Meta (malla 3D del cuarto guardada en el Space Setup) ----------
    static void AgregarMallaGlobal()
    {
        var escena = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (escena.path != RutaEscena || Object.FindAnyObjectByType<ARMeshManager>(FindObjectsInactive.Include) != null) return;
        var origen = Object.FindAnyObjectByType<XROrigin>();
        if (origen == null) { Debug.LogWarning("[Quest AR] No hay XR Origin para la malla global."); return; }

        // Material: celeste semitransparente que se ve sobre el passthrough
        const string rutaMat = Carpeta + "/MallaGlobal.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(rutaMat);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            mat.SetFloat("_Surface", 1);
            mat.SetFloat("_Blend", 0);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0);
            mat.SetFloat("_Cull", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            mat.SetColor("_BaseColor", new Color(0.2f, 0.85f, 1f, 0.25f));
            AssetDatabase.CreateAsset(mat, rutaMat);
        }

        // Prefab de cada trozo de malla: se dibuja y tiene collider (el dado y los cubos se apoyan)
        const string rutaPrefab = Carpeta + "/Malla Global.prefab";
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(rutaPrefab);
        if (prefab == null)
        {
            var temp = new GameObject("Malla Global");
            temp.AddComponent<MeshFilter>();
            var r = temp.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            temp.AddComponent<MeshCollider>();
            prefab = PrefabUtility.SaveAsPrefabAsset(temp, rutaPrefab);
            Object.DestroyImmediate(temp);
        }

        // ARMeshManager debe ser HIJO del XR Origin
        var go = new GameObject("Malla global (Meta)");
        go.transform.SetParent(origen.transform, false);
        var meshes = go.AddComponent<ARMeshManager>();
        meshes.meshPrefab = prefab.GetComponent<MeshFilter>();
        meshes.normals = true;
        meshes.enabled = false; // se activa cuando el usuario da el permiso USE_SCENE

        var colocar = Object.FindAnyObjectByType<ColocarCubo>();
        if (colocar != null) { colocar.detectorDeMalla = meshes; EditorUtility.SetDirty(colocar); }

        EditorSceneManager.MarkSceneDirty(escena);
        EditorSceneManager.SaveScene(escena);
    }

    // ---------- Oclusión, gestos y menú de control ----------
    const string RutaPoses = "Assets/Samples/XR Hands/1.10.0/Gestures/Hand Poses/";

    static void AgregarControles()
    {
        var escena = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (escena.path != RutaEscena) return;
        var origen = Object.FindAnyObjectByType<XROrigin>();
        if (origen == null || origen.Camera == null || origen.CameraFloorOffsetObject == null) { Debug.LogWarning("[Quest AR] No hay XR Origin para los controles."); return; }
        var offset = origen.CameraFloorOffsetObject.transform;
        var agarrar = Object.FindAnyObjectByType<AgarrarConManos>();

        // 1) Oclusión: profundidad del entorno en la cámara (se enciende al dar el permiso USE_SCENE)
        var camGO = origen.Camera.gameObject;
        var gestor = camGO.GetComponent<AROcclusionManager>();
        if (gestor == null)
        {
            gestor = camGO.AddComponent<AROcclusionManager>();
            gestor.requestedEnvironmentDepthMode = EnvironmentDepthMode.Fastest;
            gestor.enabled = false;
        }
        var oclusion = camGO.GetComponent<ARShaderOcclusion>();
        if (oclusion == null) oclusion = camGO.AddComponent<ARShaderOcclusion>();
        oclusion.occlusionShaderMode = AROcclusionShaderMode.HardOcclusion;

        // Materiales del dado y de los cubos con el shader que se esconde detrás de lo real
        var ocluible = Shader.Find("QuestAR/Ocluible");
        if (ocluible == null) Debug.LogWarning("[Quest AR] No se encontró el shader QuestAR/Ocluible.");
        else
        {
            var mats = new System.Collections.Generic.List<Material>();
            var cubo = AssetDatabase.LoadAssetAtPath<Material>(Carpeta + "/Cubo.mat");
            if (cubo != null) mats.Add(cubo);
            if (agarrar != null && agarrar.dado != null)
                foreach (var r in agarrar.dado.GetComponentsInChildren<Renderer>(true)) mats.AddRange(r.sharedMaterials);
            foreach (var m in mats)
            {
                if (m == null || m.shader == ocluible) continue;
                var tex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : null;
                var color = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
                m.shader = ocluible;
                m.SetTexture("_BaseMap", tex);
                m.SetColor("_BaseColor", color);
                EditorUtility.SetDirty(m);
            }
        }

        // 2) Controles (estado de la app)
        var controles = Object.FindAnyObjectByType<ControlesApp>();
        if (controles == null) controles = new GameObject("Controles").AddComponent<ControlesApp>();
        controles.gestorOclusion = gestor;
        controles.oclusionShader = oclusion;
        controles.malla = Object.FindAnyObjectByType<ARMeshManager>(FindObjectsInactive.Include);
        controles.planos = origen.GetComponent<ARPlaneManager>();
        controles.agarrar = agarrar;
        EditorUtility.SetDirty(controles);

        // 3) Gestos (pulgar arriba / abajo / shaka) con las poses oficiales de XR Hands
        var gestos = Object.FindAnyObjectByType<GestosDeMano>();
        if (gestos == null) gestos = new GameObject("Gestos").AddComponent<GestosDeMano>();
        foreach (var ev in offset.GetComponentsInChildren<UnityEngine.XR.Hands.XRHandTrackingEvents>(true))
        {
            if (ev.handedness == UnityEngine.XR.Hands.Handedness.Left) gestos.manoIzquierda = ev;
            else if (ev.handedness == UnityEngine.XR.Hands.Handedness.Right) gestos.manoDerecha = ev;
        }
        if (gestos.manoIzquierda == null || gestos.manoDerecha == null) Debug.LogWarning("[Quest AR] No se encontraron las dos manos (XRHandTrackingEvents) para los gestos.");
        gestos.pulgarArriba = AssetDatabase.LoadAssetAtPath<UnityEngine.XR.Hands.Gestures.XRHandPose>(RutaPoses + "Thumbs Up.asset");
        gestos.pulgarAbajo = AssetDatabase.LoadAssetAtPath<UnityEngine.XR.Hands.Gestures.XRHandPose>(RutaPoses + "Thumbs Down.asset");
        gestos.shaka = AssetDatabase.LoadAssetAtPath<UnityEngine.XR.Hands.Gestures.XRHandPose>(RutaPoses + "Shaka.asset");
        if (gestos.pulgarArriba == null) Debug.LogWarning("[Quest AR] No se encontraron las poses en " + RutaPoses);
        gestos.controles = controles;
        EditorUtility.SetDirty(gestos);

        // 4) Menú en la muñeca izquierda
        const string rutaMat = Carpeta + "/BotonMenu.mat";
        var matBoton = AssetDatabase.LoadAssetAtPath<Material>(rutaMat);
        if (matBoton == null)
        {
            matBoton = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            AssetDatabase.CreateAsset(matBoton, rutaMat);
        }
        var menu = Object.FindAnyObjectByType<MenuMuneca>(FindObjectsInactive.Include);
        if (menu == null) menu = new GameObject("Menú de muñeca").AddComponent<MenuMuneca>();
        menu.controles = controles;
        menu.origenTracking = offset;
        menu.materialBoton = matBoton;
        menu.Construir();
        EditorUtility.SetDirty(menu);

        EditorSceneManager.MarkSceneDirty(escena);
        EditorSceneManager.SaveScene(escena);
    }
}
