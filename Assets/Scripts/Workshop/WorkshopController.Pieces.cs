using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;

namespace CardboardPets.Workshop
{
    /// <summary>
    /// Accesorios de varias piezas sueltas (cuernos, orejas, antenas). Con "Piezas unidas" apagado, cada pieza se dibuja
    /// entera; con el espejo sale además su reflejo del otro lado, y se pueden sumar más. Todas forman un solo accesorio
    /// y conservan el lugar que tenían entre sí en el cartón.
    /// </summary>
    public partial class WorkshopController
    {
        const float TwinGap = 0.15f;                      // lo más que se acerca a la línea una pieza que sale repetida

        static bool joinedPieces = true;                  // el interruptor "Piezas unidas" (se recuerda al volver)
        bool? pendingJoined;                              // lo que se acaba de tocar en el panel
        readonly List<Vector2[]> cutParts = new List<Vector2[]>();    // las piezas además de cutPolygon

        bool Separate => accessoryMode && !joinedPieces;
        bool Twin => Separate && mirrorMode;              // se dibuja una pieza entera y sale también su reflejo
        bool Mirroring => Symmetric || Twin;
        /// <summary>Dibujando o cortando otra pieza: las anteriores siguen en la hoja.</summary>
        bool Adding => accessoryMode && state != State.Done && cutPolygon != null;

        /// <summary>Encender o apagar "Piezas unidas" antes de dibujar.</summary>
        public void SetJoined(bool value)
        {
            if (!accessoryMode || state != State.Draw || cutPolygon != null || value == joinedPieces) return;
            joinedPieces = value;
            ResetDrawing();
        }

        /// <summary>Un punto del trazo de una pieza que sale repetida: se queda de un lado de la línea.</summary>
        void AddTwinPoint(Vector2 m)
        {
            rawStroke.Add(m);
            float balance = 0f;
            foreach (var p in rawStroke) balance += p.x - AxisX;
            side = balance < 0f ? -1f : 1f;
            stroke.Clear();
            foreach (var p in rawStroke) stroke.Add(new Vector2(AxisX + side * Mathf.Max(side * (p.x - AxisX), TwinGap), p.y));
        }

        static List<Vector2> TwinOf(IList<Vector2> loop)
        {
            var list = new List<Vector2>(loop.Count);
            for (int i = loop.Count - 1; i >= 0; i--) list.Add(new Vector2(2f * AxisX - loop[i].x, loop[i].y));
            return list;
        }

        /// <summary>¿La pieza (y su reflejo) quedan aparte de las que ya están cortadas?</summary>
        /// <summary>¿Los dos lazos están separados (sin tocarse ni uno dentro del otro)?</summary>
        static bool Apart(IList<Vector2> a, IList<Vector2> b)
        {
            const float margin = 0.1f;
            if (PolygonUtils.Contains(a, b[0]) || PolygonUtils.Contains(b, a[0])) return false;
            foreach (var p in a)
            {
                PolygonUtils.ClosestPointOnClosed(b, p, out float d);
                if (d < margin) return false;
            }
            for (int i = 0; i < a.Count; i++)
                for (int j = 0; j < b.Count; j++)
                    if (PolygonUtils.SegmentsCross(a[i], a[(i + 1) % a.Count], b[j], b[(j + 1) % b.Count])) return false;
            return true;
        }

        bool FitsAmongPieces(IList<Vector2> loop)
        {
            if (cutPolygon == null) return true;
            var mirrored = Twin ? TwinOf(loop) : null;
            if (!Apart(loop, cutPolygon) || (mirrored != null && !Apart(mirrored, cutPolygon))) return false;
            foreach (var other in cutParts)
                if (!Apart(loop, other) || (mirrored != null && !Apart(mirrored, other))) return false;
            return true;
        }

        /// <summary>Lo recién cortado pasa a formar parte del accesorio.</summary>
        void AddPieces(List<Vector2> poly)
        {
            if (cutPolygon == null)
            {
                cutPolygon = poly;
                cutParts.Clear();
                ClearHoles();
            }
            else
            {
                history.Add(Snapshot(true));
                future.Clear();
                cutParts.Add(poly.ToArray());
            }
            if (Twin) cutParts.Add(TwinOf(poly).ToArray());
            holeMirror = mirrorMode;
            CenterCutAxis();
        }

        /// <summary>Vuelve a poner las piezas de un accesorio en curso (al volver desde el paso siguiente).</summary>
        void RestoreParts(List<Vector2[]> saved)
        {
            cutParts.Clear();
            if (saved != null)
            {
                cutParts.AddRange(saved);
                aside = 0f;
            }
            CenterCutAxis();
        }

        /// <summary>Quita las líneas de dibujo y de corte (las piezas quedan puestas en su lugar).</summary>
        void ClearCutLines()
        {
            stroke.Clear();
            rawStroke.Clear();
            RefreshStrokeLine(false);
            ClearTrail();
            trailLine.positionCount = 0;
            ClearMirrorLines();
        }

        void StartAnotherPiece()
        {
            SetHoleTool(HoleTool.None);
            state = State.Draw;
            aside = 0f;
            drawing = cutting = wholeFigure = false;
            undoneStroke = null;
            contour = null;
            cutDistance = 0f;
            ClearCutLines();
            LayGuides();
            SpawnPiece(cutPolygon, false);
        }

        /// <summary>Se deja de sumar piezas sin cortar la que se estaba haciendo.</summary>
        void FinishAdding()
        {
            drawing = cutting = false;
            contour = null;
            ClearCutLines();
            ShowGuides(false);
            precision = -1f;
            state = State.Done;
        }

        void RemoveLastPiece()
        {
            if (!CanRemovePiece) return;
            precision = -1f;
            UndoHole();
        }

        /// <summary>El primer lugar libre para una forma del panel cuando ya hay piezas cortadas (null = no queda).</summary>
        Vector2? FreeSpot(List<Vector2> centered)
        {
            float[] columns = Twin ? new[] { 2.2f, 5f } : new[] { 1.2f, 4.8f, -2.4f };
            foreach (float y in new[] { 0f, 2.8f, -2.8f })
                foreach (float x in columns)
                {
                    var placed = new List<Vector2>(centered.Count);
                    foreach (var p in centered) placed.Add(p + new Vector2(x, y));
                    if (FitsAmongPieces(placed)) return new Vector2(x, y);
                }
            return null;
        }

        // ------------------------------------------------------------------ Panel

        void DrawJoinedToggle()
        {
            bool joined = GUILayout.Toggle(joinedPieces, joinedPieces ? "Piezas unidas: activado" : "Piezas unidas: desactivado", GUI.skin.button, GUILayout.Height(28));
            if (joined != joinedPieces) pendingJoined = joined;
            if (GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                UiKit.Hint("<b>Activado:</b> el accesorio es una sola pieza · <b>Desactivado:</b> piezas sueltas (con espejo salen de a dos: cuernos, orejas, alas)");
        }

        // ------------------------------------------------------------------ Pruebas

        /// <summary>Herramienta de pruebas: dibuja un óvalo como si fuera el trazo del mouse y lo deja listo para cortar.</summary>
        public void DebugDrawOval(float x, float y, float rx, float ry)
        {
            if (state != State.Draw) return;
            stroke.Clear();
            rawStroke.Clear();
            for (int i = 0; i <= 60; i++)
            {
                float a = i / 60f * Mathf.PI * 2f;
                var p = new Vector2(x + Mathf.Cos(a) * rx, y + Mathf.Sin(a) * ry);
                if (Twin) AddTwinPoint(p); else stroke.Add(p);
            }
            RefreshStrokeLine(false);
            CloseStroke();
        }

        public void DebugAnotherPiece() => StartAnotherPiece();
    }
}
