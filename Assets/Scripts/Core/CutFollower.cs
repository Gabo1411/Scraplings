using System.Collections.Generic;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>
    /// La hoja del cúter siguiendo una línea dibujada. El corte puede hacerse en cualquiera de los dos sentidos:
    /// al empezar a mover el mouse se elige el sentido (el del trazo o el contrario) según hacia dónde se va, y
    /// desde ahí el progreso se mide por longitud de arco sobre el contorno.
    ///
    /// Para que la hoja no "se vuelva loca":
    ///  - el progreso solo avanza (nunca salta hacia atrás) y como máximo MaxSpeed unidades por segundo;
    ///  - solo mira una ventana corta alrededor de lo ya cortado (no se confunde con otro tramo cercano);
    ///  - si el mouse se aleja demasiado de la línea, la hoja se queda donde estaba hasta que vuelva.
    /// </summary>
    public class CutFollower
    {
        public const float Back = 0.5f;               // cuánto puede mirar hacia atrás
        public const float Ahead = 1.6f;              // y hacia adelante (por cuadro)
        public const float MaxSpeed = 90f;            // unidades de contorno por segundo
        public const float LoseDistance = 1.8f;       // más lejos que esto de la línea, no avanza
        public const float DecideDistance = 0.6f;     // cuánto hay que moverse para elegir el sentido
        public const float DecideMargin = 0.2f;       // cuánto más cerca de una rama que de la otra hace falta estar
        public const float DecideWindow = 2.2f;       // si aún es ambiguo a esta distancia, se elige igual

        readonly List<Vector2> forwardPts, backwardPts;
        readonly ContourPath forward, backward;
        ContourPath active;

        public int Direction { get; private set; }            // 0 = sin decidir, +1 = como se dibujó, -1 = al revés
        public float Param { get; private set; }              // longitud de arco ya cortada, en el sentido elegido
        public Vector2 Blade { get; private set; }
        Vector2 smoothRaw;                                    // el mouse suavizado (la parte "a pulso" de la hoja)
        public Vector2 SmoothRaw => smoothRaw;
        public float Length => forward.Length;
        public Vector2 Start => forwardPts[0];
        /// <summary>Dónde termina el corte: donde empezó o, si la línea es abierta, en su otra punta.</summary>
        public Vector2 End => open ? forwardPts[forwardPts.Count - 1] : forwardPts[0];
        readonly bool open;

        /// <param name="open">La línea no se cierra (la media silueta de una decoración): se corta de una punta a la otra.</param>
        public CutFollower(IList<Vector2> contour, bool open = false)
        {
            this.open = open;
            forwardPts = new List<Vector2>(contour);
            if (open)
            {
                forward = new ContourPath(forwardPts, true);
                active = forward;
                Direction = 1;
                Blade = forwardPts[0];
                return;
            }
            // El mismo contorno recorrido al revés, empezando también en el primer punto.
            backwardPts = new List<Vector2> { forwardPts[0] };
            for (int i = forwardPts.Count - 1; i >= 1; i--) backwardPts.Add(forwardPts[i]);
            forward = new ContourPath(forwardPts);
            backward = new ContourPath(backwardPts);
            Blade = forwardPts[0];
        }

        /// <summary>Desde dónde se empieza o se sigue cortando.</summary>
        public Vector2 Anchor => active != null ? active.PointAt(Param) : Start;

        /// <summary>El corte arrancó con el mouse en "mouse".</summary>
        public void Begin(Vector2 mouse) { Blade = mouse; smoothRaw = mouse; }

        /// <summary>Punto del contorno (en el sentido elegido) a esa longitud de arco.</summary>
        public Vector2 PointOnPath(float s) => active != null ? active.PointAt(s) : Start;

        /// <summary>Un paso de la hoja: raw = posición del mouse en el mundo.</summary>
        public void Step(Vector2 raw, float assist, float dt, float sharpness)
        {
            Vector2 pinned;
            if (active == null)
            {
                // Aún sin sentido: la hoja sigue el punto más cercano de cualquiera de las dos ramas desde el inicio
                // y se espera a que el mouse deje claro hacia dónde va.
                float sF = forward.ProjectInWindow(raw, 0f, 0f, DecideWindow, out Vector2 cF);
                float sB = backward.ProjectInWindow(raw, 0f, 0f, DecideWindow, out Vector2 cB);
                float dF = Vector2.Distance(raw, cF), dB = Vector2.Distance(raw, cB);
                pinned = dB < dF ? cB : cF;

                float moved = Vector2.Distance(raw, Start);
                if (moved >= DecideDistance && (Mathf.Abs(dF - dB) >= DecideMargin || moved >= DecideWindow))
                {
                    Direction = dB < dF ? -1 : 1;
                    active = Direction > 0 ? forward : backward;
                    Param = Direction > 0 ? sF : sB;
                }
            }
            else
            {
                float s = active.ProjectInWindow(raw, Param, Back, Ahead, out Vector2 closest);
                if (Vector2.Distance(raw, closest) <= LoseDistance)
                    Param = Mathf.Max(Param, Mathf.Min(s, Param + MaxSpeed * dt));
                pinned = active.PointAt(Param);
            }

            // La parte "a pulso" se suaviza; la parte asistida va directo sobre la línea (sin retraso, así no corta esquinas).
            float k = dt <= 0f ? 1f : 1f - Mathf.Exp(-sharpness * dt);
            smoothRaw = Vector2.Lerp(smoothRaw, raw, k);
            Blade = Vector2.Lerp(smoothRaw, pinned, assist);
        }

        /// <summary>¿Se recorrió todo el contorno y la hoja volvió al inicio?</summary>
        public bool ReachedEnd(float closeRadius)
        {
            if (active == null) return false;
            float slack = Mathf.Max(0.12f, 0.01f * Length);
            return Param >= Length - slack && Vector2.Distance(Blade, End) <= closeRadius;
        }

        /// <summary>Lo que falta para cerrar la forma.</summary>
        public float Remaining => active == null ? Length : Length - Param;
    }
}
