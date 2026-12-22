using UnityEngine;
using UnityEngine.UIElements;

namespace RoadRage.UI
{
    /// Whole-course map drawn with Painter2D: routes, checkpoints and every machine still running.
    [UxmlElement]
    public partial class MiniMap : VisualElement
    {
        public MiniMap()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        Vector2 Map(Vector3 p, Bounds b)
        {
            float s = Mathf.Min(contentRect.width / b.size.x, contentRect.height / b.size.z) * .94f;
            return contentRect.center + new Vector2(p.x - b.center.x, b.center.z - p.z) * s;
        }

        void Draw(MeshGenerationContext c)
        {
            var track = RaceTrack.I;
            if (!track || contentRect.width < 10) return;
            var p = c.painter2D;
            var b = track.MapBounds;
            p.lineJoin = LineJoin.Round; p.lineCap = LineCap.Round;
            foreach (var pass in new[] { 0, 1 })
                foreach (var r in track.Routes)
                {
                    p.lineWidth = pass == 0 ? 7 : 3.5f;
                    p.strokeColor = pass == 0 ? new Color(0, 0, 0, .75f) : r.Kind switch
                    {
                        RouteKind.Highway => new Color(.93f, .89f, .8f), RouteKind.Canyon => new Color(.80f, .47f, .29f),
                        RouteKind.Industrial => new Color(.95f, .70f, .22f), RouteKind.Settlement => new Color(.62f, .68f, .48f), _ => new Color(.88f, .25f, .18f)
                    };
                    p.BeginPath();
                    p.MoveTo(Map(r.Points[0], b));
                    for (int i = 4; i < r.Points.Length; i += 4) p.LineTo(Map(r.Points[i], b));
                    p.LineTo(Map(r.Points[^1], b));
                    p.Stroke();
                }
            var me = PlayerSession.Local ? PlayerSession.Local.Vehicle : null;
            foreach (var k in track.Checkpoints)
                Dot(p, Map(k.transform.position, b), me && me.IsSpawned && NextOf(me) == k.Index ? 6 : 4, Color.black, me && NextOf(me) == k.Index ? new Color(1, .55f, .1f) : Color.white);
            foreach (var k in Pickup.All)
            {
                if (!k.Available.Value || k.Type.Value is not (PickupType.Repair or PickupType.Medkit)) continue;
                // green cross: car, white cross: crew
                var at = Map(k.transform.position, b);
                foreach (var pass in new[] { 0, 1 })
                {
                    float r = pass == 0 ? 5 : 4;
                    p.strokeColor = pass == 0 ? Color.black : k.Type.Value == PickupType.Repair ? new Color(.25f, 1, .3f) : Color.white; p.lineWidth = pass == 0 ? 5 : 2.5f;
                    p.BeginPath(); p.MoveTo(at - Vector2.right * r); p.LineTo(at + Vector2.right * r); p.MoveTo(at - Vector2.up * r); p.LineTo(at + Vector2.up * r); p.Stroke();
                }
            }
            foreach (var v in TeamVehicle.All)
            {
                if (v == me || v.Health.IsDestroyed || v.Team.Value < 0) continue;
                Dot(p, Map(v.transform.position, b), 4, Color.black, Teams.Colors[v.Team.Value]);
            }
            if (!me || me.Health.IsDestroyed) return;
            var o = Map(me.transform.position, b);
            var f = new Vector2(me.transform.forward.x, -me.transform.forward.z).normalized;
            var s = new Vector2(-f.y, f.x);
            p.fillColor = Color.white; p.strokeColor = Color.black; p.lineWidth = 2;
            p.BeginPath(); p.MoveTo(o + f * 10); p.LineTo(o - f * 6 + s * 6); p.LineTo(o - f * 3); p.LineTo(o - f * 6 - s * 6); p.ClosePath(); p.Fill(); p.Stroke();
        }

        static int NextOf(TeamVehicle v)
        {
            foreach (var r in MatchManager.I.Standings) if (r.Team == v.Team.Value) return r.NextCheckpoint;
            return 0;
        }

        static void Dot(Painter2D p, Vector2 at, float r, Color edge, Color fill)
        {
            p.fillColor = edge; p.BeginPath(); p.Arc(at, r + 1.6f, 0, 360); p.Fill();
            p.fillColor = fill; p.BeginPath(); p.Arc(at, r, 0, 360); p.Fill();
        }
    }
}