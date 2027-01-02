using System.Collections.Generic;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>
    /// La personalidad de una criatura. None = todavía sin elegir: se toma la que propone su silueta.
    /// El número se guarda en la partida y en los .scrapling: no reordenar.
    /// </summary>
    public enum Personality
    {
        None = 0,
        Calm = 1,
        Playful = 2,
        Mischievous = 3,
        Affectionate = 4,
        Shy = 5,
        Sleepy = 6,
        Curious = 7,
        Grumpy = 8,
    }

    /// <summary>Cómo se mueve y qué hace en la mesa una personalidad. En los multiplicadores, 1 = lo normal.</summary>
    public sealed class Temperament
    {
        public Personality Kind;
        public string Name, Habits;

        public float HopTime = 1f, HopHeight = 1f, HopLength = 1f, Tilt = 1f;
        public float PauseRate = 1f;            // cuánto se le acortan las pausas entre saltos
        public float BehaviorRate = 1f;         // cada cuánto busca a otra
        public float ChargeShare = 0.35f;       // de esas veces, cuántas embiste (el resto visita)
        public float KickRate = 1f;             // ganas de patear la pelota cuando la tiene al lado
        public float BallSeek = 0.45f;          // probabilidad de que un paseo vaya hacia la pelota
        public float SleepRate = 1f;            // lo rápido que se duerme de noche
        public float WakeRate = 1f;             // lo fácil que se despierta en la mano
        public float JoyHop = 0.2f;             // probabilidad de saltar en el sitio en vez de pasear
        public float AimAtOthers = 0.6f;        // al patear, probabilidad de apuntarle a otra criatura
    }

    public static class Personalities
    {
        /// <summary>En el orden en que se ofrecen.</summary>
        public static readonly Personality[] All =
        {
            Personality.Calm, Personality.Playful, Personality.Mischievous, Personality.Affectionate,
            Personality.Shy, Personality.Sleepy, Personality.Curious, Personality.Grumpy,
        };

        static readonly Temperament[] table =
        {
            new Temperament { Kind = Personality.Calm, Name = "Tranquila",
                Habits = "salta despacio y suave, hace pausas largas y casi nunca embiste",
                HopTime = 1.45f, HopHeight = 0.65f, HopLength = 0.8f, Tilt = 0.6f, PauseRate = 0.55f,
                BehaviorRate = 0.6f, ChargeShare = 0.04f, KickRate = 0.5f, BallSeek = 0.2f, JoyHop = 0.05f, AimAtOthers = 0.2f },
            new Temperament { Kind = Personality.Playful, Name = "Juguetona",
                Habits = "salta alto y seguido, y va detrás de la pelota",
                HopTime = 0.95f, HopHeight = 1.45f, Tilt = 1.15f, PauseRate = 1.6f,
                ChargeShare = 0.2f, KickRate = 2.2f, BallSeek = 0.9f, SleepRate = 0.6f, JoyHop = 0.45f },
            new Temperament { Kind = Personality.Mischievous, Name = "Traviesa",
                Habits = "va con prisas, embiste y le tira la pelota a las demás",
                HopTime = 0.7f, HopHeight = 0.9f, HopLength = 1.25f, Tilt = 1.3f, PauseRate = 1.7f,
                BehaviorRate = 1.8f, ChargeShare = 0.85f, KickRate = 1.5f, BallSeek = 0.55f, SleepRate = 0.7f, AimAtOthers = 1f },
            new Temperament { Kind = Personality.Affectionate, Name = "Cariñosa",
                Habits = "visita a las demás, se queda cerca y no embiste",
                HopTime = 0.9f, HopHeight = 1.15f, Tilt = 0.9f, PauseRate = 1.15f,
                BehaviorRate = 2.2f, ChargeShare = 0f, KickRate = 0.8f, BallSeek = 0.25f, JoyHop = 0.3f, AimAtOthers = 0.15f },
            new Temperament { Kind = Personality.Shy, Name = "Tímida",
                Habits = "da saltitos cortos, se aparta de quien se acerca y se asusta fácil",
                HopTime = 0.75f, HopHeight = 0.6f, HopLength = 0.6f, Tilt = 0.7f, PauseRate = 0.85f,
                BehaviorRate = 0.3f, ChargeShare = 0f, KickRate = 0.4f, BallSeek = 0.1f, WakeRate = 2f, JoyHop = 0.05f, AimAtOthers = 0.1f },
            new Temperament { Kind = Personality.Sleepy, Name = "Dormilona",
                Habits = "es perezosa: se duerme enseguida, echa siestas y cuesta despertarla",
                HopTime = 1.6f, HopHeight = 0.55f, HopLength = 0.75f, Tilt = 0.75f, PauseRate = 0.45f,
                BehaviorRate = 0.45f, ChargeShare = 0.1f, KickRate = 0.4f, BallSeek = 0.15f, SleepRate = 4f, WakeRate = 0.2f, JoyHop = 0.03f },
            new Temperament { Kind = Personality.Curious, Name = "Curiosa",
                Habits = "se para a mirar y va a ver las decoraciones y a las recién llegadas",
                PauseRate = 1.2f, BehaviorRate = 1.2f, ChargeShare = 0.1f, BallSeek = 0.35f },
            new Temperament { Kind = Personality.Grumpy, Name = "Gruñona",
                Habits = "va a su aire con saltos secos y embiste a quien la moleste",
                HopTime = 1.15f, HopHeight = 0.7f, HopLength = 1.1f, Tilt = 0.5f, PauseRate = 0.8f,
                BehaviorRate = 0.4f, ChargeShare = 1f, KickRate = 0.6f, BallSeek = 0.15f, JoyHop = 0.05f },
        };

        public static Temperament Of(Personality p) =>
            table[p >= Personality.Calm && p <= Personality.Grumpy ? (int)p - 1 : (int)Personality.Curious - 1];

        public static string NameOf(Personality p) => Of(p).Name;

        /// <summary>La elegida o, si no hay ninguna, la que propone la silueta.</summary>
        public static Personality Resolve(Personality chosen, IReadOnlyList<Vector2> polygon) =>
            chosen >= Personality.Calm && chosen <= Personality.Grumpy ? chosen : Suggest(polygon);

        // ------------------------------------------------------------------ La que propone la silueta

        /// <summary>
        /// Sale de las puntas y la redondez (no del tamaño). Cada tipo de silueta ofrece dos, y cuál toca lo decide la propia
        /// forma: así la misma criatura recibe siempre la misma, sin guardar nada.
        /// </summary>
        public static Personality Suggest(IReadOnlyList<Vector2> polygon)
        {
            var shape = SilhouetteTraits.Measure(polygon);
            bool second = (shape.Seed & 1) != 0;
            if (shape.Tips >= 4) return second ? Personality.Grumpy : Personality.Mischievous;
            if (shape.Tips >= 1) return second ? Personality.Shy : Personality.Playful;
            if (shape.Roundness >= SilhouetteTraits.RoundFrom) return second ? Personality.Sleepy : Personality.Calm;
            return second ? Personality.Affectionate : Personality.Curious;
        }
    }

    /// <summary>Lo que se mide de un contorno para proponer una personalidad.</summary>
    public struct SilhouetteTraits
    {
        public int Tips;               // puntas afiladas
        public float Roundness;        // 1 = un círculo
        public int Seed;               // un número propio de la forma

        const int Samples = 120;       // puntos repartidos a distancias iguales: así no importa cómo se dibujó
        const int Reach = 4;           // vecinos a cada lado con los que se mide un giro
        const float SharpTurn = 100f;  // grados: una esquina recta (90°) no es una punta
        public const float RoundFrom = 0.88f;   // un cuadrado suavizado da 0,84: que no pase por redondo

        public static SilhouetteTraits Measure(IReadOnlyList<Vector2> polygon)
        {
            var t = new SilhouetteTraits { Roundness = 0.7f };
            if (polygon == null || polygon.Count < 3) return t;
            var pts = Resample(polygon);
            if (pts == null) return t;

            // Redondez (4πA / P²) sobre el contorno algo suavizado, para que el temblor de la mano no cuente.
            var soft = (Vector2[])pts.Clone();
            for (int pass = 0; pass < 6; pass++)
            {
                var next = new Vector2[Samples];
                for (int i = 0; i < Samples; i++) next[i] = (soft[(i + Samples - 1) % Samples] + soft[i] * 2f + soft[(i + 1) % Samples]) * 0.25f;
                soft = next;
            }
            float length = 0f;
            for (int i = 0; i < Samples; i++) length += Vector2.Distance(soft[i], soft[(i + 1) % Samples]);
            if (length > 1e-4f) t.Roundness = Mathf.Clamp01(4f * Mathf.PI * Mathf.Abs(SignedArea(soft)) / (length * length));

            // Puntas: giros cerrados hacia afuera. Los puntos seguidos de una misma punta cuentan una vez.
            float side = Mathf.Sign(SignedArea(pts));
            var sharp = new bool[Samples];
            int start = -1;
            for (int i = 0; i < Samples; i++)
            {
                Vector2 into = pts[i] - pts[(i + Samples - Reach) % Samples], outOf = pts[(i + Reach) % Samples] - pts[i];
                sharp[i] = Vector2.SignedAngle(into, outOf) * side > SharpTurn;
                if (!sharp[i]) start = i;
            }
            if (start >= 0)
            {
                int quiet = Reach;
                for (int n = 1; n <= Samples; n++)
                {
                    if (!sharp[(start + n) % Samples]) { quiet++; continue; }
                    if (quiet >= Reach) t.Tips++;
                    quiet = 0;
                }
            }

            unchecked
            {
                int seed = 17;
                foreach (var v in polygon) seed = seed * 31 + Mathf.RoundToInt(v.x * 100f) * 7 + Mathf.RoundToInt(v.y * 100f);
                t.Seed = (seed >> 8) ^ seed;
            }
            return t;
        }

        static Vector2[] Resample(IReadOnlyList<Vector2> poly)
        {
            int n = poly.Count;
            float total = 0f;
            for (int i = 0; i < n; i++) total += Vector2.Distance(poly[i], poly[(i + 1) % n]);
            if (total < 1e-4f) return null;

            var result = new Vector2[Samples];
            float step = total / Samples, walked = 0f;
            int edge = 0;
            float edgeLength = Vector2.Distance(poly[0], poly[1 % n]);
            for (int i = 0; i < Samples; i++)
            {
                float at = i * step;
                while (at > walked + edgeLength && edge < n - 1)
                {
                    walked += edgeLength;
                    edge++;
                    edgeLength = Vector2.Distance(poly[edge], poly[(edge + 1) % n]);
                }
                float f = edgeLength > 1e-6f ? (at - walked) / edgeLength : 0f;
                result[i] = Vector2.Lerp(poly[edge], poly[(edge + 1) % n], f);
            }
            return result;
        }

        static float SignedArea(Vector2[] p)
        {
            float a = 0f;
            for (int i = 0, j = p.Length - 1; i < p.Length; j = i++) a += p[j].x * p[i].y - p[i].x * p[j].y;
            return a * 0.5f;
        }
    }
}
