using CardboardPets.Table;
using UnityEditor;
using UnityEngine;

namespace CardboardPets.EditorTools
{
    /// <summary>
    /// Si los scripts se recargan con el juego en marcha (por ejemplo, al guardar un cambio de código con el modo Play activo),
    /// Unity descarta todo lo que había en memoria. Aquí se guarda la partida justo antes de la recarga, así lo que hay en la
    /// mesa (criaturas, accesorios y posiciones) no se pierde; al volver a darle a Play se carga desde el disco.
    /// No hace nada fuera del modo Play. Lo que está a medias en el taller (un dibujo o una pintura sin terminar) sigue sin guardarse.
    /// </summary>
    [InitializeOnLoad]
    public static class SaveBeforeReload
    {
        static SaveBeforeReload()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeReload;       // por si el constructor corre dos veces
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeReload;
        }

        static void OnBeforeReload()
        {
            if (!EditorApplication.isPlaying) return;
            if (TableController.SaveBeforeReload()) Debug.Log("[CardboardPets] Partida guardada antes de recargar los scripts.");
        }
    }
}
