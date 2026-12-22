using System.Collections;
using System.Linq;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RoadRage.Tests
{
    /// Runs the real scene with a real (local) server. Covers the acceptance list in the design document.
    public class RaceTests
    {
        static MatchManager Match => MatchManager.I;

        static IEnumerator Until(System.Func<bool> done, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!done())
            {
                if (Time.realtimeSinceStartup > end) Assert.Fail("Timed out: " + what);
                yield return null;
            }
        }

        static IEnumerator StartRace(SeatRole seat, bool bots, int map = 0)
        {
            yield return SceneManager.LoadSceneAsync("Main");
            MapLoader.Preferred = map;
            yield return null;
            Assert.IsTrue(ConnectionManager.I.StartSolo(seat, VehicleClass.Warrior, WeaponId.AssaultRifle), ConnectionManager.I.LastError);
            yield return Until(() => Match.Phase.Value == MatchPhase.Countdown, 40, "countdown");
            Assert.AreEqual(8, TeamVehicle.All.Count);
            if (!bots) foreach (var v in TeamVehicle.All) v.GetComponent<BotCrew>().enabled = false;
            yield return Until(() => Match.RaceIsLive, 15, "race start");
        }

        [UnityTearDown]
        public IEnumerator Stop()
        {
            Time.timeScale = 1;
            if (NetworkManager.Singleton) { NetworkManager.Singleton.Shutdown(); yield return Until(() => !NetworkManager.Singleton.ShutdownInProgress, 5, "shutdown"); Object.Destroy(NetworkManager.Singleton.gameObject); }
            yield return null;
        }

        static void Place(TeamVehicle v, Vector3 pos, Quaternion rot) => v.Movement.Teleport(pos, rot);

        [UnityTest, Timeout(120000)]
        public IEnumerator Rules()
        {
            yield return StartRace(SeatRole.Driver, false);
            var cfg = GameConfig.I;
            var me = PlayerSession.Local;
            Assert.AreEqual(0, me.Team.Value); Assert.AreEqual(SeatRole.Driver, me.Role);
            TeamVehicle a = TeamVehicle.OfTeam(1), b = TeamVehicle.OfTeam(2), c = TeamVehicle.OfTeam(3);

            // seats are fixed: no changing once the race is on
            me.RequestSeatRpc(5, SeatRole.Gunner);
            yield return null;
            Assert.AreEqual(0, me.Team.Value);

            // checkpoints count only in order
            Match.OnCheckpoint(a, 2);
            Assert.AreEqual(0, a.NextCheckpoint);
            Match.OnCheckpoint(a, 0);
            Assert.AreEqual(1, a.NextCheckpoint);
            Match.OnCheckpoint(a, 0);
            Assert.AreEqual(1, a.NextCheckpoint);

            // parts break on their own and friendly fire does nothing
            a.Health.Damage(VehiclePart.Turret, 700, b);
            Assert.IsTrue(a.Health.Broken(VehiclePart.Turret));
            Assert.AreEqual(100, a.Health.Parts.Value.Engine);
            float hull = b.Health.HullPoints;
            b.Health.Damage(VehiclePart.Engine, 50, c);
            Assert.Less(b.Health.HullPoints, hull); Assert.Greater(b.Health.HullPoints, 0);

            // a gun fired at a car in front really hurts it
            var r = RaceTrack.I.Routes[0];
            Place(b, r.At(170) + Vector3.up * .5f, Quaternion.LookRotation(r.Direction(57)));
            Place(c, r.At(190) + Vector3.up * .5f, Quaternion.LookRotation(r.Direction(63)));
            yield return new WaitForSeconds(1);
            hull = c.Health.HullPoints;
            float end = Time.time + 2;
            while (Time.time < end)
            {
                var i = new SeatInput { AimPoint = c.Health.PartPosition(VehiclePart.Armor) }; i.Set(SeatButtons.Fire, true);
                b.Crew.SetBotInput(SeatRole.Gunner, i);
                yield return new WaitForFixedUpdate();
            }
            b.Crew.SetBotInput(SeatRole.Gunner, default);
            Assert.Less(c.Health.HullPoints, hull, "machine gun did no damage");
            Assert.Less(b.Weapons.Gunner.Value.Magazine, 120);

            // the same with a rocket
            hull = c.Health.HullPoints;
            end = Time.time + 1.5f;
            while (Time.time < end)
            {
                var i = new SeatInput { AimPoint = c.Health.PartPosition(VehiclePart.Armor) }; i.Set(SeatButtons.Fire, true); i.Set(SeatButtons.SecondWeapon, true);
                b.Crew.SetBotInput(SeatRole.Gunner, i);
                yield return new WaitForFixedUpdate();
            }
            b.Crew.SetBotInput(SeatRole.Gunner, default);
            Assert.Less(c.Health.HullPoints, hull - 40, "rocket did no damage");

            // downed, interrupted revive, full revive at 30 %, and only once
            var d = TeamVehicle.OfTeam(4);
            d.Health.Damage(VehiclePart.Gunner, 100, b);
            Assert.AreEqual(CrewState.Downed, d.Crew.Get(SeatRole.Gunner).State);
            var help = new SeatInput(); help.Set(SeatButtons.Revive, true);
            d.Crew.SetBotInput(SeatRole.Shooter, help);
            yield return new WaitForSeconds(2);
            Assert.AreEqual(CrewState.Reviving, d.Crew.Get(SeatRole.Gunner).State);
            d.Health.Damage(VehiclePart.Shooter, 5, b);
            yield return new WaitForSeconds(.2f);
            Assert.AreEqual(CrewState.Downed, d.Crew.Get(SeatRole.Gunner).State);
            Assert.AreEqual(0, d.Crew.Get(SeatRole.Gunner).ReviveProgress);
            yield return new WaitForSeconds(cfg.ReviveDuration - .5f);
            Assert.AreNotEqual(CrewState.Active, d.Crew.Get(SeatRole.Gunner).State, "revive was too fast");
            yield return new WaitForSeconds(1.5f);
            Assert.AreEqual(CrewState.Active, d.Crew.Get(SeatRole.Gunner).State);
            Assert.AreEqual(30, d.Crew.Get(SeatRole.Gunner).Health);
            d.Health.Damage(VehiclePart.Gunner, 100, b);
            Assert.AreEqual(CrewState.Dead, d.Crew.Get(SeatRole.Gunner).State);

            // pickups
            // the first crate up the road, facing along the road so the nitro check below has room
            var p = Object.FindObjectsByType<Pickup>().Where(q => q.Available.Value).OrderBy(q => (q.transform.position - r.At(260)).sqrMagnitude).First();
            Place(d, p.transform.position + Vector3.up * .4f, Quaternion.LookRotation(r.Direction(87)));
            yield return new WaitForSeconds(.4f);
            Assert.IsFalse(p.Available.Value, "pickup was not collected");

            // nitro spends energy
            d.Nitro.Add(100);
            var boost = new SeatInput { Throttle = 1 }; boost.Set(SeatButtons.Nitro, true);
            d.Crew.SetBotInput(SeatRole.Driver, boost);
            yield return new WaitForSeconds(2);
            Assert.IsTrue(d.Nitro.Active.Value);
            Assert.That(d.Nitro.Amount.Value, Is.InRange(40f, 60f));
            Assert.Greater(d.Velocity.magnitude, 8);
            d.Crew.SetBotInput(SeatRole.Driver, default);

            // no health: critical, explosion, whole crew out
            a.Health.Damage(VehiclePart.FuelTank, 50000, b);
            Assert.IsTrue(a.Health.IsCritical); Assert.IsFalse(a.Health.IsDestroyed);
            yield return new WaitForSeconds(cfg.CriticalDuration + .5f);
            Assert.IsTrue(a.Health.IsDestroyed);
            for (int i = 0; i < 3; i++) Assert.AreEqual(CrewState.Eliminated, a.Crew.Members[i].State);
            Assert.AreEqual(1, b.Kills);
            Match.OnCheckpoint(a, 1);
            Assert.AreEqual(1, a.NextCheckpoint, "a wreck passed a checkpoint");

            // the player's own machine answers to the player's input
            var mine = me.Vehicle;
            float t0 = Time.time;
            while (Time.time < t0 + 1.5f) { me.SubmitInputRpc(new SeatInput { Throttle = 1 }); yield return null; }
            Assert.Greater(mine.Velocity.magnitude, 5);

            // first valid finisher wins
            for (int i = 0; i <= RaceTrack.I.FinishIndex; i++) Match.OnCheckpoint(c, i);
            Assert.AreEqual(3, Match.Winner.Value);
            Assert.AreEqual(MatchPhase.Finished, Match.Phase.Value);
            foreach (var row in Match.Standings) if (row.Place == 1) Assert.AreEqual(3, row.Team);
            Match.ReturnToLobby();
            yield return null;
            Assert.AreEqual(0, TeamVehicle.All.Count);
        }

        /// Shredded tires and a nearly dead machine must steer exactly like a healthy one.
        [UnityTest, Timeout(120000)]
        public IEnumerator DamageKeepsHandling()
        {
            yield return StartRace(SeatRole.Shooter, false);
            var v = TeamVehicle.OfTeam(2); var r = RaceTrack.I.Routes[0];
            var turned = new float[2]; var slid = new float[2];
            for (int run = 0; run < 2; run++)
            {
                if (run == 1)
                {
                    // the class is random and a Juggernaut shrugs off a lot, so keep hitting until the tires are gone
                    foreach (var tire in new[] { VehiclePart.FrontTires, VehiclePart.RearTires }) for (int k = 0; k < 30 && !v.Health.Broken(tire); k++) v.Health.Damage(tire, 100, null);
                    Assert.IsTrue(v.Health.Broken(VehiclePart.FrontTires) && v.Health.Broken(VehiclePart.RearTires));
                }
                Place(v, r.At(60) + Vector3.up * .5f, Quaternion.LookRotation(r.Direction(20)));
                float end = Time.time + 6, yaw = v.transform.eulerAngles.y;
                while (Time.time < end)
                {
                    float left = end - Time.time;
                    v.Crew.SetBotInput(SeatRole.Driver, new SeatInput { Throttle = 1, Steer = left > 2 ? 0 : left > 1 ? .8f : -.8f });
                    yield return new WaitForFixedUpdate();
                    float now = v.transform.eulerAngles.y;
                    turned[run] += Mathf.Abs(Mathf.DeltaAngle(yaw, now)); yaw = now;
                    if (v.Body.linearVelocity.magnitude > 5) slid[run] = Mathf.Max(slid[run], Vector3.Angle(Vector3.ProjectOnPlane(v.Body.linearVelocity, Vector3.up), v.transform.forward));
                }
                v.Crew.SetBotInput(SeatRole.Driver, default);
            }
            Debug.Log($"[Test] healthy turned {turned[0]:0} slid {slid[0]:0}, shredded turned {turned[1]:0} slid {slid[1]:0}");
            Assert.That(turned[1], Is.EqualTo(turned[0]).Within(12)); Assert.That(slid[1], Is.EqualTo(slid[0]).Within(8));
        }

        /// A badly hit machine burns until a repair kit puts it out; medkits heal people and nothing else.
        [UnityTest, Timeout(120000)]
        public IEnumerator FireAndHealing()
        {
            yield return StartRace(SeatRole.Shooter, false);
            var cfg = GameConfig.I; var v = TeamVehicle.OfTeam(3); float full = v.Spec.Health;
            foreach (var type in new[] { PickupType.Repair, PickupType.Medkit })
                Assert.GreaterOrEqual(RaceTrack.I.Pickups.Count(q => q.Possible.Length == 1 && q.Possible[0] == type), RaceTrack.I.Checkpoints.Length, "too few " + type);

            v.Health.Damage(VehiclePart.Armor, 20, null);
            Assert.IsFalse(v.Health.Burning.Value, "a scratch started a fire");
            while (v.Health.HullPoints > full * cfg.BurnBelow) v.Health.Damage(VehiclePart.Armor, 40, null);
            Assert.IsTrue(v.Health.Burning.Value);
            float hull = v.Health.HullPoints;
            yield return new WaitForSeconds(3);
            Assert.That(hull - v.Health.HullPoints, Is.InRange(full * cfg.BurnPerSecond * 2.5f, full * cfg.BurnPerSecond * 3.5f));

            IEnumerator Take(PickupType type)
            {
                var p = Pickup.All.First(q => q.Available.Value && q.Type.Value == type);
                Place(v, p.transform.position + Vector3.up * .4f, Quaternion.identity);
                yield return new WaitForSeconds(.4f);
                Assert.IsFalse(p.Available.Value, type + " was not collected");
            }

            v.Health.Damage(VehiclePart.Gunner, 70, null);
            Assert.AreEqual(30, v.Crew.Get(SeatRole.Gunner).Health);
            hull = v.Health.HullPoints;
            yield return Take(PickupType.Medkit);
            Assert.AreEqual(80, v.Crew.Get(SeatRole.Gunner).Health); Assert.IsTrue(v.Health.Burning.Value); Assert.Less(v.Health.HullPoints, hull);
            hull = v.Health.HullPoints;
            yield return Take(PickupType.Repair);
            Assert.IsFalse(v.Health.Burning.Value); Assert.Greater(v.Health.HullPoints, hull); Assert.AreEqual(80, v.Crew.Get(SeatRole.Gunner).Health);
            hull = v.Health.HullPoints;
            yield return new WaitForSeconds(1);
            Assert.AreEqual(hull, v.Health.HullPoints, .01f);

            // left alone, the fire finishes the machine
            v.Health.Damage(VehiclePart.FuelTank, 20, null);
            while (v.Health.HullPoints > full * .05f) v.Health.Damage(VehiclePart.Armor, 20, null);
            yield return Until(() => v.Health.IsDestroyed, 20, "burning down");
        }
        /// Every map must be finishable: all sections connect and no bend, slope or prop stops the bots.
        [UnityTest, Timeout(240000)]
        public IEnumerator BotsFinishAFullRace([NUnit.Framework.Range(0, 11)] int map)
        {
            yield return StartRace(SeatRole.Shooter, true, map);
            Assert.AreEqual(map, MapLoader.I.Loaded); Assert.AreEqual(MapCatalog.Get(map).Title, RaceTrack.I.MapName);
            float t0 = Time.time, next = 0;
            Time.timeScale = 4;
            while (Match.RaceIsLive)
            {
                if (Time.time > next)
                {
                    next = Time.time + 15;
                    Debug.Log($"[Test] t={Time.time - t0:0} " + string.Join(" | ", TeamVehicle.All.OrderBy(v => v.Team.Value).Select(v =>
                        $"{v.Team.Value}{(v.Health.IsDestroyed ? "X" : "")} cp{v.NextCheckpoint} p{RaceTrack.I.Progress(v.transform.position, v.NextCheckpoint):0.00} {v.Velocity.magnitude * 3.6f:0}kmh h{v.Health.Hull.Value:0.00}")));
                }
                Assert.Less(Time.time - t0, 480, "nobody finished");
                yield return null;
            }
            float took = Time.time - t0;
            Debug.Log($"[Test] race took {took:0}s, winner {Match.Winner.Value}, eliminated {TeamVehicle.All.Count(v => v.Health.IsDestroyed)}");
            Assert.GreaterOrEqual(Match.Winner.Value, 0);
            Assert.Greater(took, 60, "the race is too short");
        }
    }
}