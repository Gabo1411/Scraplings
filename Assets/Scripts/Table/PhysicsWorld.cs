using UnityEngine;

namespace CardboardPets.Table
{
    /// <summary>
    /// Las superficies de la sala que "existen" para las físicas: suelo, paredes, tablero y patas de la mesa.
    /// Son colliders invisibles; solo importan cuando una criatura se suelta fuera de la mesa y pasa a ser un
    /// cuerpo rígido. La gravedad está ajustada a la escala del juego: las criaturas miden ~1,5 unidades y
    /// representan recortes de cartón de unos 15–20 cm, así que cae rápido, como una pieza pequeña de verdad.
    /// </summary>
    public static class PhysicsWorld
    {
        public const float Gravity = 60f;
        static PhysicsMaterial surface;

        static PhysicsMaterial Surface()
        {
            if (surface == null)
                surface = new PhysicsMaterial("RoomSurface")
                {
                    bounciness = 0.10f, dynamicFriction = 0.55f, staticFriction = 0.65f,
                    frictionCombine = PhysicsMaterialCombine.Average, bounceCombine = PhysicsMaterialCombine.Average
                };
            return surface;
        }

        static void Box(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            var c = go.AddComponent<BoxCollider>();
            c.size = size;
            c.sharedMaterial = Surface();
        }

        /// <summary>Crea los colliders. tableTopY = altura de la superficie del tapete.</summary>
        public static Transform Build(Transform parent, Vector2 tableSize, float tableHeight, float tableTopY)
        {
            var root = new GameObject("PhysicsWorld").transform;
            root.SetParent(parent, false);

            float hx = RoomBuilder.HalfX, hz = RoomBuilder.HalfZ;
            Box(root, "Floor", new Vector3(0f, -1f, 0f), new Vector3((hx + 2f) * 2f, 2f, (hz + 2f) * 2f));
            Box(root, "WallLeft", new Vector3(-hx - 1f, 15f, 0f), new Vector3(2f, 30f, (hz + 2f) * 2f));
            Box(root, "WallRight", new Vector3(hx + 1f, 15f, 0f), new Vector3(2f, 30f, (hz + 2f) * 2f));
            Box(root, "WallBack", new Vector3(0f, 15f, hz + 1f), new Vector3((hx + 2f) * 2f, 30f, 2f));
            Box(root, "WallFront", new Vector3(0f, 15f, -hz - 1f), new Vector3((hx + 2f) * 2f, 30f, 2f));

            // Mesa: tablero (con el tapete) y cuatro patas
            float topBottom = tableHeight - 0.25f;
            Box(root, "TableTop", new Vector3(0f, (tableTopY + topBottom) * 0.5f, 0f), new Vector3(tableSize.x, tableTopY - topBottom, tableSize.y));
            float lx = tableSize.x * 0.5f - 0.7f, lz = tableSize.y * 0.5f - 0.7f, legH = tableHeight - 0.25f;
            for (int i = 0; i < 4; i++)
                Box(root, "Leg" + i, new Vector3(i % 2 == 0 ? -lx : lx, legH * 0.5f, i < 2 ? -lz : lz), new Vector3(0.55f, legH, 0.55f));
            return root;
        }
    }
}
