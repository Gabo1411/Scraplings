using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CardboardPets.Viewer
{
    /// <summary>
    /// Prototipo 2 — Visor de la extrusión 2D -> lámina de cartón 3D.
    /// Parte siempre de la figura recortada en el taller (ShapeStore). Si la pieza fue pintada
    /// (Prototipo 3) se ve la pintura en el frente. La cámara orbita sola tras 10 s de inactividad.
    /// </summary>
    public class ExtrusionViewer : MonoBehaviour
    {
        public const float DefaultThickness = 0.25f;
        public const float IdleSecondsBeforeSpin = 10f;

        [Header("Criatura")]
        public float creatureSize = 3f;
        [Range(0.02f, 0.6f)] public float thickness = DefaultThickness;

        Camera cam;
        GameObject creature, ground;
        Mesh mesh;
        Material plainMat, edgeMat, paintedMat;

        List<Vector2> source;
        List<Vector2[]> sourceHoles, sourceParts;
        int polyCount, triCount, vertCount;
        string status = "";

        float yaw = -30f, pitch = 18f, dist = 7f;
        float idleTime;
        float lastThickness;
        Rect panelRect;

        void Awake()
        {
            // Ignora el valor guardado en la escena; un accesorio recuerda el grosor que se le eligió.
            thickness = ActiveWork.IsAccessory ? Mathf.Clamp(AccessoryDraft.Thickness * creatureSize, 0.02f, 0.6f) : DefaultThickness;

            cam = Camera.main;
            cam.orthographic = false;
            cam.fieldOfView = 35f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = WorkshopSet.Dark;

            // Taller: la pieza sobre el tapete de corte, iluminada por la lámpara de escritorio.
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.27f, 0.21f, 0.16f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogDensity = 0.022f;
            RenderSettings.fogColor = WorkshopSet.Dark;
            QualitySettings.shadowDistance = 50f;
            var oldLight = FindFirstObjectByType<Light>();
            if (oldLight != null && oldLight.type == LightType.Directional) oldLight.enabled = false;

            plainMat = CardboardTextures.LitMaterial(CardboardTextures.CreateFace(512, 11));
            edgeMat = CardboardTextures.LitMaterial(CardboardTextures.CreateEdge());

            ground = new GameObject("Desk");
            ground.transform.SetParent(transform, false);
            WorkshopSet.Build(ground.transform, false);

            lastThickness = thickness;
            LoadShape();
        }

        // ------------------------------------------------------------------ Datos

        void LoadShape()
        {
            List<Vector2> poly;
            if (ActiveWork.HasShape)
            {
                poly = new List<Vector2>(ActiveWork.Shape);
                status = "";
            }
            else
            {
                // Sin recorte no hay nada que mostrar: figura de reserva para que la escena no quede vacía.
                poly = SampleShapes.Get(3);
                status = "Todavía no hay una figura recortada. Volvé al taller y cortá una.";
            }

            if (!PolygonUtils.TryClean(poly, 0.0005f, 1e-4f, out var clean, out string err))
            {
                status = "Figura inválida: " + err;
                return;
            }
            source = PolygonUtils.NormalizeShapeToBase(clean, ActiveWork.Holes, ActiveWork.Parts, creatureSize, out sourceHoles, out sourceParts);
            Rebuild();
        }

        /// <summary>Qué parte de la figura abarca la pintura de un accesorio (si se recortó después de pintarlo, menos o más).</summary>
        Rect PaintUv()
        {
            Rect area = AccessoryDraft.PaintArea;
            if (!ActiveWork.IsAccessory || !ActiveWork.HasShape || !ActiveWork.HasPaint || area.width <= 0f) return default;
            Rect from = PolygonUtils.Bounds(ActiveWork.Shape, ActiveWork.Parts), to = PolygonUtils.Bounds(source, sourceParts);
            float k = to.width / Mathf.Max(from.width, 1e-4f);
            return new Rect(to.min + (area.min - from.min) * k, area.size * k);
        }

        Material FrontMaterial()
        {
            if (ActiveWork.HasShape && ActiveWork.HasPaint)
            {
                if (paintedMat == null) paintedMat = CardboardTextures.PaintedMaterial(ActiveWork.PaintFinal);
                return paintedMat;
            }
            return plainMat;
        }

        void Rebuild()
        {
            if (source == null) return;
            if (creature == null)
            {
                creature = new GameObject("CardboardCreature");
                creature.AddComponent<MeshFilter>();
                creature.AddComponent<MeshRenderer>();
            }
            if (mesh != null) Destroy(mesh);

            mesh = CardboardMeshBuilder.Build(source, thickness, uvArea: PaintUv(), holes: sourceHoles, parts: sourceParts);
            creature.GetComponent<MeshFilter>().sharedMesh = mesh;
            // Submeshes: 0 frente (pintura si existe), 1 canto, 2 dorso liso.
            creature.GetComponent<MeshRenderer>().sharedMaterials = new[] { FrontMaterial(), edgeMat, plainMat };
            creature.transform.position = Vector3.zero;

            polyCount = source.Count;
            vertCount = mesh.vertexCount;
            triCount = (int)((mesh.GetIndexCount(0) + mesh.GetIndexCount(1) + mesh.GetIndexCount(2)) / 3);
            lastThickness = thickness;
            if (ActiveWork.IsAccessory) AccessoryDraft.Thickness = thickness / creatureSize;
        }

        // ------------------------------------------------------------------ Cámara / entrada

        void Update()
        {
            bool overUi = PointerOverPanel();
            bool dragging = !overUi && (Input.GetMouseButton(0) || Input.GetMouseButton(1));
            float scroll = overUi ? 0f : Input.mouseScrollDelta.y;

            if (dragging)
            {
                yaw += Input.GetAxis("Mouse X") * 4f;
                pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * 4f, 2f, 85f);
            }
            if (!Mathf.Approximately(scroll, 0f)) dist = Mathf.Clamp(dist - scroll * 0.6f, 3f, 16f);

            // Rotación automática: arranca tras 10 s sin tocar la cámara y se detiene al instante al tocarla.
            if (dragging || !Mathf.Approximately(scroll, 0f)) idleTime = 0f;
            else
            {
                idleTime += Time.deltaTime;
                if (idleTime >= IdleSecondsBeforeSpin)
                {
                    float ease = Mathf.Clamp01((idleTime - IdleSecondsBeforeSpin) / 1.5f); // arranque suave
                    yaw += 20f * ease * Time.deltaTime;
                }
            }

            Vector3 target = new Vector3(0f, creatureSize * 0.45f, 0f);
            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            cam.transform.position = target - rot * Vector3.forward * dist;
            cam.transform.rotation = rot;

            if (!Mathf.Approximately(thickness, lastThickness)) Rebuild();
        }

        bool PointerOverPanel()
        {
            Vector2 gui = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y) / UiKit.GuiScale;
            return panelRect.Contains(gui) || UiKit.PointerBlocked(Input.mousePosition);
        }

        // ------------------------------------------------------------------ UI

        void OnGUI()
        {
            float s = UiKit.GuiScale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            UiKit.BeginUi();
            Vector2 gs = UiKit.ScreenGui;

            if (!string.IsNullOrEmpty(status) && Event.current.type == EventType.Layout) { UiKit.Toast(status, 4f); status = ""; }

            panelRect = new Rect(10, 52, 320, 156);
            UiTheme.BeginPanel(ref panelRect, ActiveWork.IsAccessory ? "Accesorios · Extrusión" : "Taller · Extrusión a cartón");

            thickness = UiTheme.LabeledSlider("Grosor", thickness, 0.02f, 0.6f, $"{thickness:0.00}");
            UiKit.Hint("<b>Arrastra</b> para orbitar · <b>Rueda</b> zoom · si no tocas la cámara, gira sola");

            GUILayout.FlexibleSpace();
            if (GUILayout.Button(WebBridge.Safe("Siguiente  ▶"), GUILayout.Height(34))) SceneManager.LoadScene(SceneNames.Personalizar);
            if (GUILayout.Button(WebBridge.Safe("◀  Volver"))) SceneManager.LoadScene(ActiveWork.IsAccessory ? SceneNames.Accesorios : SceneNames.Recorte);
            GUILayout.EndArea();

            if (ActiveWork.IsAccessory) UiKit.ModeBanner(gs.x, "Haciendo un accesorio");
            else
            {
                int step = UiKit.Stepper(gs.x, UiKit.StepExtrude);
                if (step >= 0) SceneManager.LoadScene(UiKit.SceneForStep(step));
            }
            UiKit.ScaleButtons(gs.x);
            UiKit.EndUi();
        }
    }
}
