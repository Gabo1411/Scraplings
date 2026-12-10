using System.Collections.Generic;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>
    /// Nombres para los Scraplings: cortos, cariñosos y un poco absurdos. Evita repetir los que ya existen
    /// (si se acaban todos, agrega un número: «Pipa 2»).
    /// </summary>
    public static class NameGenerator
    {
        static readonly string[] Names =
        {
            "Pipa", "Bobi", "Tuerca", "Migas", "Pelusa", "Chispa", "Rulo", "Nube", "Mochi", "Fideo",
            "Gominola", "Pompón", "Cuchi", "Lupa", "Churro", "Canela", "Tofu", "Chicle", "Pixel", "Bruma",
            "Tizón", "Pachi", "Ñoño", "Quilla", "Zapi", "Moka", "Tallarín", "Cacao", "Brisa", "Pepito",
            "Lunita", "Garabato", "Mota", "Chiquito", "Panqué", "Trufa", "Kiwi", "Bolita", "Ratón", "Sultán",
            "Perico", "Mangu", "Tito", "Yoyo", "Nacho", "Pelota", "Burbuja", "Cosquillas", "Capicúa", "Doña Tijera",
            "Don Cartón", "Sir Pegamento", "Madame Grapa", "Cojín", "Bizcocho", "Ñandú", "Pupa", "Cuco", "Titi", "Lalo",
            "Frijol", "Mimi", "Pochi", "Tarta", "Zanahoria", "Arrugas", "Remolino", "Tilín", "Bongo", "Lentejuela",
            "Muffin", "Cometa", "Pestaña", "Trompo", "Sopa", "Flan", "Gorrión", "Chocolate", "Mermelada", "Pelotón",
        };

        public static int PoolSize => Names.Length;

        /// <summary>Un nombre al azar que no esté en "taken". Con una semilla da siempre el mismo resultado (útil para pruebas).</summary>
        public static string Random(IEnumerable<string> taken = null, int? seed = null)
        {
            var used = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            if (taken != null) foreach (var t in taken) if (!string.IsNullOrWhiteSpace(t)) used.Add(t.Trim());

            var rng = seed.HasValue ? new System.Random(seed.Value) : new System.Random(System.Environment.TickCount ^ UnityEngine.Random.Range(0, int.MaxValue));

            var free = new List<string>();
            foreach (var n in Names) if (!used.Contains(n)) free.Add(n);
            if (free.Count > 0) return free[rng.Next(free.Count)];

            // Se acabaron: un nombre cualquiera con el primer número libre.
            string baseName = Names[rng.Next(Names.Length)];
            for (int i = 2; ; i++)
            {
                string candidate = baseName + " " + i;
                if (!used.Contains(candidate)) return candidate;
            }
        }

        /// <summary>Primer "Prefijo N" libre entre los nombres dados (se calcula con lo que existe, sin contador guardado).</summary>
        public static string FirstFreeNumbered(string prefix, IEnumerable<string> taken)
        {
            var used = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            if (taken != null) foreach (var t in taken) if (!string.IsNullOrWhiteSpace(t)) used.Add(t.Trim());
            for (int i = 1; ; i++)
            {
                string candidate = prefix + " " + i;
                if (!used.Contains(candidate)) return candidate;
            }
        }
    }
}
