using System;
using System.IO;
using CardboardPets.Core;
using CardboardPets.Menu;
using CardboardPets.Painting;
using CardboardPets.Table;
using CardboardPets.Viewer;
using CardboardPets.Workshop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CardboardPets.EditorTools
{
    /// <summary>Genera las escenas de los prototipos y las registra en Build Settings.</summary>
    public static class PrototypeSceneBuilder
    {
        const string ScenesDir = "Assets/Scenes";

        [MenuItem("CardboardPets/Build Prototype Scenes")]
        public static void BuildAll()
        {
            Directory.CreateDirectory(ScenesDir);
            string p0 = BuildScene(SceneNames.Menu, typeof(MainMenuController));
            string p1 = BuildScene(SceneNames.Recorte, typeof(WorkshopController));
            string p2 = BuildScene(SceneNames.Extrusion, typeof(ExtrusionViewer));
            string p3 = BuildScene(SceneNames.Personalizar, typeof(PaintController));
            string pa = BuildScene(SceneNames.Accesorios, typeof(WorkshopController),
                                   c => ((WorkshopController)c).accessoryMode = true);
            string p4 = BuildScene(SceneNames.Mesa, typeof(TableController));

            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(p0, true),
                new EditorBuildSettingsScene(p1, true),
                new EditorBuildSettingsScene(p2, true),
                new EditorBuildSettingsScene(p3, true),
                new EditorBuildSettingsScene(pa, true),
                new EditorBuildSettingsScene(p4, true),
            };
            AssetDatabase.SaveAssets();
            Debug.Log("[CardboardPets] Escenas generadas: " + p0 + ", " + p1 + ", " + p2 + ", " + p3 + ", " + pa + ", " + p4);
        }

        /// <summary>Solo el menú de inicio (no pisa las otras escenas).</summary>
        [MenuItem("CardboardPets/Build Menu Scene")]
        public static void BuildMenuOnly()
        {
            Directory.CreateDirectory(ScenesDir);
            BuildScene(SceneNames.Menu, typeof(MainMenuController));
            BuildSettingsGuard.Ensure();
            AssetDatabase.SaveAssets();
        }

        static string BuildScene(string sceneName, Type controllerType, Action<Component> configure = null)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.AddComponent<Camera>();
            camGo.AddComponent<AudioListener>();

            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            light.transform.rotation = Quaternion.Euler(35f, -20f, 0f);

            var ctrl = new GameObject("Controller");
            var comp = ctrl.AddComponent(controllerType);
            configure?.Invoke(comp);

            string path = $"{ScenesDir}/{sceneName}.unity";
            EditorSceneManager.SaveScene(scene, path);
            return path;
        }
    }
}
