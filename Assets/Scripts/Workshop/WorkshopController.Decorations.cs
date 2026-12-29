using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CardboardPets.Workshop
{
    /// <summary>
    /// El taller haciendo una decoración. En cruz: se dibuja media silueta a un lado de la línea del medio, se refleja
    /// en el otro y se corta solo esa mitad. Con base: se dibuja y se corta la figura entera, y el disco sale solo.
    /// </summary>
    public partial class WorkshopController
    {
        const float FloorY = -3.4f;                       // la línea del piso, en la hoja
        const float MinHalf = 0.3f;                       // lo más que se acerca el trazo a la línea del medio
        const float FootTrim = 0.2f;                      // cuánto se aplana el pie
        const float MaxHalf = 6f;                         // para que el reflejo no se salga de la hoja

        bool decorationMode;                              // haciendo una decoración (de cualquiera de los dos tipos)
        bool based;                                       // ...de las de base redonda
        bool? pendingBased;                               // lo que se acaba de elegir en el panel
        bool Symmetric => decorationMode && !based;       // media silueta con espejo
        readonly List<LineRenderer> baseDashes = new List<LineRenderer>();    // cómo va a quedar la base
        float side = 1f;                                  // de qué lado se está dibujando: -1 o +1
        readonly List<Vector2> rawStroke = new List<Vector2>();     // el trazo tal como lo hizo el mouse
        List<Vector2> cutHalf;                            // la media silueta cortada: x = distancia al eje
        LineRenderer mirrorStroke, mirrorFiber, mirrorTrail, mirrorCore;
        readonly List<GameObject> guides = new List<GameObject>();

        float AxisX => presetOffset.x;

        static readonly string[] HalfPresetNames = { "Pino", "Árbol", "Hongo" };

        // Medias siluetas: x = distancia al eje, y = altura sobre el piso.
        static readonly Vector2[][] HalfPresets =
        {
            new[] { V(0f, 0f), V(0.5f, 0f), V(0.5f, 1.2f), V(2.6f, 1.2f), V(1.1f, 2.9f), V(2f, 2.9f), V(0.7f, 4.5f), V(1.4f, 4.5f), V(0f, 6.4f) },
            new[] { V(0f, 0f), V(0.55f, 0f), V(0.5f, 2f), V(1.6f, 2f), V(2.5f, 2.7f), V(2.3f, 3.6f), V(2.7f, 4.4f), V(1.9f, 5.3f), V(1.3f, 5.3f), V(0.8f, 6.1f), V(0f, 6.3f) },
            new[] { V(0f, 0f), V(1f, 0f), V(0.7f, 2.8f), V(2.9f, 2.8f), V(2.7f, 4f), V(1.9f, 5f), V(1f, 5.5f), V(0f, 5.7f) },
        };

        static readonly string[] BasePresetNames = { "Cartel", "Farol", "Cactus" };

        // Figuras enteras sobre base: x desde el centro, y = altura sobre el piso.
        static readonly Vector2[][] BasePresets =
        {
            new[] { V(-0.35f, 0f), V(0.35f, 0f), V(0.35f, 2.4f), V(2.4f, 2.4f), V(2.4f, 5f), V(-2.4f, 5f), V(-2.4f, 2.4f), V(-0.35f, 2.4f) },
            new[] { V(-0.7f, 0f), V(0.7f, 0f), V(0.7f, 0.4f), V(0.25f, 0.7f), V(0.25f, 3.3f), V(0.8f, 3.6f), V(1.1f, 5f), V(1.6f, 5f), V(0.35f, 5.9f),
                    V(0.35f, 6.4f), V(-0.35f, 6.4f), V(-0.35f, 5.9f), V(-1.6f, 5f), V(-1.1f, 5f), V(-0.8f, 3.6f), V(-0.25f, 3.3f), V(-0.25f, 0.7f),
                    V(-0.7f, 0.4f) },
            new[] { V(-0.6f, 0f), V(0.6f, 0f), V(0.6f, 1.9f), V(1.7f, 1.9f), V(2.2f, 2.5f), V(2.2f, 4.3f), V(1.9f, 4.6f), V(1.3f, 4.6f), V(1.1f, 4.3f),
                    V(1.1f, 3.1f), V(0.6f, 3.1f), V(0.6f, 5.6f), V(0.3f, 6.1f), V(-0.3f, 6.1f), V(-0.6f, 5.6f), V(-0.6f, 2.5f), V(-1.1f, 2.5f),
                    V(-1.1f, 3.7f), V(-1.4f, 4f), V(-1.9f, 4f), V(-2.2f, 3.7f), V(-2.2f, 1.9f), V(-1.7f, 1.3f), V(-0.6f, 1.3f) },
        };

        static Vector2 V(float x, float y) => new Vector2(x, y);

        Vector2 ToSheet(Vector2 half, float onSide) => new Vector2(AxisX + onSide * half.x, half.y);
        Vector3 Reflect(Vector3 p) => new Vector3(2f * AxisX - p.x, p.y, p.z);

        /// <summary>La línea del piso, la del medio (en cruz) o la base que va saliendo (con base).</summary>
        void BuildDecorationGuides()
        {
            mirrorStroke = MakeLine("MirrorStroke", new Color(0.18f, 0.12f, 0.1f, 0.45f), 0.055f, -0.3f);
            mirrorFiber = MakeLine("MirrorFiber", new Color(0.98f, 0.84f, 0.60f, 0.75f), 0.17f, -0.33f);
            mirrorTrail = MakeLine("MirrorTrail", new Color(0.17f, 0.10f, 0.05f), 0.08f, -0.35f);
            mirrorCore = MakeLine("MirrorCore", new Color(0.03f, 0.02f, 0.01f), 0.032f, -0.37f);

            for (int i = 0; i < 28; i++)
            {
                var dash = MakeLine("BaseDash", new Color(0.3f, 0.18f, 0.1f, 0.55f), 0.035f, -0.26f);
                dash.positionCount = 3;
                baseDashes.Add(dash);
            }
            LayGuides();
        }

        /// <summary>Las guías del tipo elegido.</summary>
        void LayGuides()
        {
            foreach (var g in guides) Destroy(g);
            guides.Clear();
            if (Symmetric) Dashed(new Vector2(AxisX, FloorY - 0.3f), new Vector2(AxisX, 4.2f));
            Dashed(new Vector2(AxisX - 4.5f, FloorY), new Vector2(AxisX + 4.5f, FloorY));
        }

        void ShowGuides(bool on)
        {
            foreach (var g in guides) g.SetActive(on);
        }

        /// <summary>Cambiar entre "en cruz" y "con base" antes de dibujar.</summary>
        public void SetBased(bool value)
        {
            if (!decorationMode || state != State.Draw || value == based) return;
            based = DecorationDraft.ChooseBase = value;
            drawing = false;
            stroke.Clear();
            rawStroke.Clear();
            undoneStroke = null;
            mirrorStroke.positionCount = 0;
            RefreshStrokeLine(false);
            LayGuides();
        }

        /// <summary>El disco punteado bajo la figura: se acomoda y se agranda con lo que se va dibujando.</summary>
        void UpdateBasePreview()
        {
            if (pendingBased.HasValue) { SetBased(pendingBased.Value); pendingBased = null; }

            bool show = based && state != State.Done;
            foreach (var d in baseDashes) d.gameObject.SetActive(show);
            if (!show) return;

            var center = new Vector2(AxisX, FloorY);
            float radius = 1.6f;
            if (stroke.Count > 2)
            {
                Rect b = PolygonUtils.Bounds(stroke);
                if (b.width > 0.3f && b.height > 0.3f)
                {
                    var shape = StandeeShape.FlattenFoot(stroke);
                    StandeeShape.Foot(shape, out float left, out float right);
                    center = new Vector2((left + right) * 0.5f, PolygonUtils.Bounds(shape).yMin);
                    radius = StandeeShape.BaseRadius(shape);
                }
            }
            for (int i = 0; i < baseDashes.Count; i++)
                for (int k = 0; k < 3; k++)
                {
                    float a = (i + k * 0.3f) / baseDashes.Count * Mathf.PI * 2f;
                    baseDashes[i].SetPosition(k, new Vector3(center.x + Mathf.Cos(a) * radius, center.y + Mathf.Sin(a) * radius * 0.24f, -0.26f));
                }
        }

        /// <summary>Al soltar el trazo de una figura con base: lo de abajo se aplana.</summary>
        void CloseFoot()
        {
            var flat = StandeeShape.FlattenFoot(stroke);
            stroke.Clear();
            stroke.AddRange(flat);
        }

        void UseBasePreset(int index)
        {
            undoneStroke = null;
            drawing = false;
            var pts = new List<Vector2>();
            foreach (var p in BasePresets[index]) pts.Add(new Vector2(AxisX + p.x, p.y + FloorY));
            stroke.Clear();
            stroke.AddRange(PolygonUtils.Resample(pts, strokeSpacing));
            BeginCut();
        }

        void Dashed(Vector2 from, Vector2 to)
        {
            const float dash = 0.22f, gap = 0.16f;
            float length = Vector2.Distance(from, to);
            Vector2 dir = (to - from) / length;
            for (float d = 0f; d < length; d += dash + gap)
            {
                var line = MakeLine("Guide", new Color(0.3f, 0.18f, 0.1f, 0.4f), 0.035f, -0.25f);
                Vector2 a = from + dir * d, b = from + dir * Mathf.Min(length, d + dash);
                line.positionCount = 2;
                line.SetPosition(0, new Vector3(a.x, a.y, -0.25f));
                line.SetPosition(1, new Vector3(b.x, b.y, -0.25f));
                guides.Add(line.gameObject);
            }
        }

        void StartHalfStroke(Vector2 m)
        {
            rawStroke.Clear();
            AddHalfPoint(m);
        }

        /// <summary>
        /// Suma un punto del mouse y rehace el trazo del lado donde está la mayor parte de él: no cruza la línea del
        /// medio ni baja del piso. (Así, empezar apenas del otro lado no aplasta el dibujo.)
        /// </summary>
        void AddHalfPoint(Vector2 m)
        {
            rawStroke.Add(m);
            float balance = 0f;
            foreach (var p in rawStroke) balance += p.x - AxisX;
            side = balance < 0f ? -1f : 1f;
            stroke.Clear();
            foreach (var p in rawStroke)
                stroke.Add(new Vector2(AxisX + side * Mathf.Clamp(side * (p.x - AxisX), MinHalf, MaxHalf), Mathf.Max(p.y, FloorY)));
        }

        List<Vector2> CutHalfOnSheet()
        {
            var list = new List<Vector2>(cutHalf.Count);
            foreach (var p in cutHalf) list.Add(ToSheet(p, side));
            return list;
        }

        /// <summary>Al soltar: las puntas van a la línea del medio y el pie se aplana. false = no sirve el trazo.</summary>
        bool CloseHalf()
        {
            var local = new List<Vector2>(stroke.Count);
            foreach (var p in stroke) local.Add(new Vector2(Mathf.Max(0f, side * (p.x - AxisX)), p.y));

            stroke.Clear();
            if (!SymmetricShape.TryHalf(local, MinHalf, FootTrim, cleanEpsilon, minArea, out var half, out string error))
            {
                message = error;
                RefreshStrokeLine(false);
                return false;
            }
            foreach (var p in half) stroke.Add(ToSheet(p, side));
            return true;
        }

        void UseHalfPreset(int index)
        {
            side = 1f;
            undoneStroke = null;
            drawing = false;
            stroke.Clear();
            foreach (var p in HalfPresets[index]) stroke.Add(ToSheet(new Vector2(p.x, p.y + FloorY), side));
            BeginCut();
        }

        /// <summary>Lo cortado de un lado, más su reflejo: la pieza entera.</summary>
        bool TryMirrorCut(IList<Vector2> raw, out List<Vector2> poly, out string error)
        {
            poly = null;
            var local = new List<Vector2>(raw.Count + 1);
            foreach (var p in raw) local.Add(new Vector2(Mathf.Max(0f, side * (p.x - AxisX)), p.y));
            Vector2 end = follower.End;
            local.Add(new Vector2(Mathf.Max(0f, side * (end.x - AxisX)), end.y));

            if (!SymmetricShape.TryHalf(local, MinHalf, 0f, cleanEpsilon, minArea, out var half, out error)) return false;
            cutHalf = half;
            poly = SymmetricShape.Full(half);
            for (int i = 0; i < poly.Count; i++) poly[i] = ToSheet(poly[i], 1f);
            return true;
        }

        void RefreshMirrorStroke()
        {
            mirrorStroke.positionCount = stroke.Count;
            for (int i = 0; i < stroke.Count; i++)
                mirrorStroke.SetPosition(i, Reflect(new Vector3(stroke[i].x, stroke[i].y, -0.3f)));
        }

        void SyncMirrorTrail(Vector3[] pts)
        {
            var mirrored = new Vector3[pts.Length];
            for (int i = 0; i < pts.Length; i++) mirrored[i] = Reflect(pts[i]);
            foreach (var line in new[] { mirrorFiber, mirrorTrail, mirrorCore })
            {
                line.positionCount = mirrored.Length;
                line.SetPositions(mirrored);
            }
        }

        /// <summary>La pieza recortada pasa a la mesa; allí se encastran las dos láminas.</summary>
        void DecorationToTable()
        {
            if (DecorationDraft.Piece == null) return;
            DecorationDraft.Finish();
            LeaveDecoration();
        }

        /// <summary>A la pantalla de pintura con lo recién cortado (todavía no está en la mesa).</summary>
        void PaintDecoration()
        {
            if (DecorationDraft.Piece == null) return;
            DecorationDraft.Painting = true;
            SceneManager.LoadScene(SceneNames.Personalizar);
        }

        /// <summary>Volviendo de pintarla: el recorte sigue en la hoja, como quedó.</summary>
        void ShowDecorationCut()
        {
            if (based) cutPolygon = new List<Vector2>(DecorationDraft.CutOutline);
            else
            {
                side = DecorationDraft.Side;
                cutHalf = new List<Vector2>(DecorationDraft.CutHalf);
                var full = SymmetricShape.Full(cutHalf);
                for (int i = 0; i < full.Count; i++) full[i] = ToSheet(full[i], 1f);
                cutPolygon = full;
            }
            SpawnPiece(cutPolygon, false);
            ShowGuides(false);
            precision = -1f;
            state = State.Done;
        }

        void LeaveDecoration()
        {
            DecorationDraft.Clear();
            SceneManager.LoadScene(SceneNames.Mesa);
        }

        /// <summary>
        /// Herramienta de pruebas: dibuja a pulso media silueta de ese lado, como con el mouse (incluye pasarse de la
        /// línea del medio y del piso).
        /// </summary>
        public void DebugDrawHalf(float onSide)
        {
            var path = new[] { V(-0.4f, -3.9f), V(1f, -3.3f), V(0.8f, -1f), V(2.8f, -0.4f), V(1.6f, 0.8f), V(2.4f, 1.6f), V(1.4f, 2.8f), V(0.5f, 3.2f) };
            stroke.Clear();
            rawStroke.Clear();
            for (int i = 0; i + 1 < path.Length; i++)
                for (int k = 0; k < 16; k++)
                {
                    Vector2 p = Vector2.Lerp(path[i], path[i + 1], k / 16f);
                    AddHalfPoint(new Vector2(AxisX + onSide * p.x, p.y));
                }
            RefreshStrokeLine(false);
            if (CloseHalf()) BeginCut();
        }

        /// <summary>Herramienta de pruebas: corta de una vez la línea que haya (para las capturas y las pruebas).</summary>
        public void DebugAutoCut() => AutoCut();
    }
}
