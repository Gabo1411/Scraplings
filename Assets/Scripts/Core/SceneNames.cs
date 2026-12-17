namespace CardboardPets.Core
{
    /// <summary>Nombres de las escenas del flujo (deben coincidir con los archivos de Assets/Scenes).</summary>
    public static class SceneNames
    {
        public const string Menu = "P0_Menu";                    // menú de inicio
        public const string Recorte = "P1_Recorte";
        public const string Extrusion = "P2_Extrusion";
        public const string Personalizar = "P3_Personalizar";    // "Personalizar a tu criatura": pintura + accesorios
        public const string Accesorios = "P3_Accesorios";        // recortar o elegir piezas de cartón para pegar
        public const string Mesa = "P4_Mesa";
    }
}
