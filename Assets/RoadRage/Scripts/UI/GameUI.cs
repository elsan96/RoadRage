using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace RoadRage.UI
{
    /// Menu, lobby, HUD, pause and results. Structure lives in GameUI.uxml, looks in GameUI.uss.
    [RequireComponent(typeof(UIDocument))]
    public class GameUI : MonoBehaviour
    {
        public static GameUI I { get; private set; }

        static readonly string[] SeatNames = { "DRIVER", "HEAVY GUNNER", "TACTICAL SHOOTER" };
        static readonly string[] SeatHints =
        {
            "WASD drive   SPACE handbrake / drift   SHIFT nitro   F revive   BACKSPACE reset",
            "MOUSE aim   LMB fire   RMB zoom   1 / 2 machine gun / rockets   R reload   F revive",
            "MOUSE aim   LMB fire   RMB zoom   R reload   Q EMP   E mine   F revive"
        };
        static readonly WeaponId[] Personal = { WeaponId.AssaultRifle, WeaponId.Shotgun, WeaponId.SniperRifle };

        VisualElement _root, _menu, _lobby, _hud, _results, _pause, _markers, _hitMarker, _crosshair, _teams, _downed;
        Label _announce, _sub, _lobbyInfo, _menuError, _prompt;
        MiniMap _map;
        SeatRole _soloSeat = SeatRole.Driver;
        VehicleClass _vehicle = VehicleClass.Warrior;
        WeaponId _weapon = WeaponId.AssaultRifle;
        bool _connecting, _paused;
        float _announceUntil, _hitUntil, _promptUntil;
        int _lastCount = -1;
        string _lobbyKey = "", _resultsKey = "";

        class Marker { public VisualElement Root, Bar; public Label Name; }
        readonly Dictionary<TeamVehicle, Marker> _enemy = new();
        VisualElement _goal; Label _goalText;
        readonly List<(Label label, float until)> _feed = new();

        T Q<T>(string id) where T : VisualElement => _root.Q<T>(id);
        Label L(string id) => _root.Q<Label>(id);

        void Awake() => I = this;
        void OnDestroy() { MatchManager.PhaseChanged -= OnPhase; if (I == this) I = null; }

        void Start()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;
            _menu = Q<VisualElement>("menu"); _lobby = Q<VisualElement>("lobby"); _hud = Q<VisualElement>("hud");
            _results = Q<VisualElement>("results"); _pause = Q<VisualElement>("pause"); _markers = Q<VisualElement>("markers");
            _hitMarker = Q<VisualElement>("hitMarker"); _crosshair = Q<VisualElement>("crosshair"); _teams = Q<VisualElement>("teams"); _downed = Q<VisualElement>("downed");
            _announce = L("announce"); _sub = L("announceSub"); _lobbyInfo = L("lobbyInfo"); _menuError = L("menuError"); _prompt = L("prompt");
            _map = Q<MiniMap>("miniMap");

            // menu
            var name = Q<TextField>("nameField"); name.value = ConnectionManager.PlayerName;
            name.RegisterValueChangedCallback(e => ConnectionManager.PlayerName = e.newValue);
            var ip = Q<TextField>("ipField"); ip.value = PlayerPrefs.GetString("rr.ip", "127.0.0.1");
            ip.RegisterValueChangedCallback(e => PlayerPrefs.SetString("rr.ip", e.newValue));
            Options(Q<VisualElement>("soloSeat"), SeatNames, () => (int)_soloSeat, i => _soloSeat = (SeatRole)i);
            Loadout(Q<VisualElement>("menuVehicle"), Q<VisualElement>("menuWeapon"));
            Loadout(Q<VisualElement>("lobbyVehicle"), Q<VisualElement>("lobbyWeapon"));
            Click("soloButton", () => ConnectionManager.I.StartSolo(_soloSeat, _vehicle, _weapon));
            Click("hostButton", () => ConnectionManager.I.StartHost());
            Click("joinButton", () => _connecting = ConnectionManager.I.Join(ip.value));
            Click("quitButton", Application.Quit);
            // lobby
            Click("startButton", () =>
            {
                var me = PlayerSession.Local;
                if (!me) return;
                if (MatchManager.I.HostStarts.Value && me.IsServer) me.StartMatchRpc(); else me.SetReadyRpc(!me.Ready.Value);
            });
            Click("leaveButton", ConnectionManager.I.Leave);
            Click("resultsLeave", ConnectionManager.I.Leave);
            Click("resultsAgain", () => { if (MatchManager.I.IsServer) MatchManager.I.ReturnToLobby(); });
            // pause
            Click("resumeButton", () => SetPaused(false));
            Click("pauseLeave", () => { SetPaused(false); ConnectionManager.I.Leave(); });
            Slide("volumeSlider", PlayerPrefs.GetFloat("rr.volume", .8f), v => { AudioListener.volume = v; PlayerPrefs.SetFloat("rr.volume", v); });
            Slide("musicSlider", Atmosphere.MusicVolume, v => Atmosphere.MusicVolume = v);
            Slide("sensSlider", SeatCameraRig.Sensitivity, v => SeatCameraRig.Sensitivity = v);

            _goal = new VisualElement { pickingMode = PickingMode.Ignore }; _goal.AddToClassList("goal");
            var arrow = new VisualElement(); arrow.AddToClassList("goal-diamond"); _goal.Add(arrow);
            _goalText = new Label(); _goalText.AddToClassList("goal-text"); _goal.Add(_goalText);
            _markers.Add(_goal);

            MatchManager.PhaseChanged += OnPhase;
            ConnectionManager.I.Stopped += () => { _connecting = false; _menuError.text = ConnectionManager.I.LastError; };
        }

        // ---------------------------------------------------------------- helpers
        void Click(string id, System.Action act) => Q<Button>(id).clicked += () => { Fx.Sound2D("UIClick", .5f); act(); };

        void Slide(string id, float value, System.Action<float> set)
        {
            var s = Q<Slider>(id); s.value = value;
            s.RegisterValueChangedCallback(e => set(e.newValue));
        }

        static void Show(VisualElement e, bool on) => e.EnableInClassList("hidden", !on);

        static void Options(VisualElement host, string[] names, System.Func<int> get, System.Action<int> set)
        {
            var buttons = new List<Button>();
            void Refresh() { for (int k = 0; k < buttons.Count; k++) buttons[k].EnableInClassList("option-on", k == get()); }
            for (int i = 0; i < names.Length; i++)
            {
                int n = i;
                var b = new Button { text = names[i] };
                b.AddToClassList("option");
                b.clicked += () => { Fx.Sound2D("UIClick", .5f); set(n); Refresh(); };
                buttons.Add(b); host.Add(b);
            }
            Refresh();
            host.schedule.Execute(Refresh).Every(300);
        }

        void Loadout(VisualElement vehicles, VisualElement weapons)
        {
            Options(vehicles, GameConfig.I.Vehicles.Select(v => $"{v.Class.ToString().ToUpper()}\n<size=12>{v.Description}</size>").ToArray(), () => (int)_vehicle, i => { _vehicle = (VehicleClass)i; SendLoadout(); });
            Options(weapons, Personal.Select(w => GameConfig.I.Weapon(w).DisplayName.ToUpper()).ToArray(), () => System.Array.IndexOf(Personal, _weapon), i => { _weapon = Personal[i]; SendLoadout(); });
        }

        void SendLoadout() { if (PlayerSession.Local) PlayerSession.Local.RequestLoadoutRpc(_vehicle, _weapon); }

        void SetPaused(bool on) { _paused = on; LocalInput.Blocked = on; Show(_pause, on); }

        public void Announce(string text, string sub = "", float time = 2.2f)
        {
            _announce.text = text; _sub.text = sub; _announceUntil = Time.time + time;
        }

        void Feed(string text)
        {
            var l = new Label(text); l.AddToClassList("feed-line");
            var host = Q<VisualElement>("feed");
            host.Add(l); _feed.Add((l, Time.time + 6));
            while (_feed.Count > 6) { _feed[0].label.RemoveFromHierarchy(); _feed.RemoveAt(0); }
        }

        static bool Mine(int team) => PlayerSession.Local && PlayerSession.Local.Team.Value == team;

        // ---------------------------------------------------------------- events from the match
        void OnPhase(MatchPhase p)
        {
            _lastCount = -1; _resultsKey = _lobbyKey = "";
            switch (p)
            {
                case MatchPhase.Countdown:
                    _enemy.Clear(); _markers.Query(className: "marker").ForEach(m => m.RemoveFromHierarchy());
                    StartCoroutine(AlignWhenReady());
                    break;
                case MatchPhase.Racing: Announce("GO!", "Three players. One machine. No mercy.", 1.8f); Fx.Sound2D("GoHorn", .8f); break;
                case MatchPhase.CriticalRace: Announce("SANDSTORM", "The leader is on the final highway", 3); break;
                case MatchPhase.Finished:
                    int w = MatchManager.I.Winner.Value;
                    Announce(w < 0 ? "NO SURVIVORS" : Mine(w) ? "VICTORY" : "RACE OVER", w < 0 ? "" : Teams.Hud(w, Teams.Names[w]) + " wins the race", 6);
                    Fx.Sound2D(Mine(w) ? "GoHorn" : "Checkpoint", .8f);
                    break;
            }
            if (p != MatchPhase.Racing && p != MatchPhase.CriticalRace && p != MatchPhase.Countdown) SetPaused(false);
        }

        System.Collections.IEnumerator AlignWhenReady()
        {
            for (int i = 0; i < 120 && !(PlayerSession.Local && PlayerSession.Local.Vehicle); i++) yield return null;
            if (PlayerSession.Local && PlayerSession.Local.Vehicle) SeatCameraRig.I.Align(PlayerSession.Local.Vehicle);
        }

        public void OnCheckpoint(int team, int index)
        {
            if (!Mine(team) || index == RaceTrack.I.FinishIndex) return;
            Announce("CHECKPOINT", RaceTrack.I.Checkpoints[index].DisplayName); Fx.Sound2D("Checkpoint", .7f);
        }

        public void OnEliminated(int team, int killer)
        {
            Feed(killer >= 0 ? $"{Teams.Hud(killer, Teams.Names[killer])} destroyed {Teams.Hud(team, Teams.Names[team])}" : $"{Teams.Hud(team, Teams.Names[team])} is out");
            if (Mine(team)) Announce("ELIMINATED", "Your machine is gone. Watching the leader.", 4);
            else if (Mine(killer)) Announce("TEAM DESTROYED", Teams.Hud(team, Teams.Names[team]));
        }

        public void OnCrewEvent(int team, SeatRole seat, CrewState s)
        {
            if (Mine(team)) Feed($"{SeatNames[(int)seat]} {(s == CrewState.Downed ? "is down!" : s == CrewState.Dead ? "is dead" : "is back in the fight")}");
        }

        public void OnPartBroken(int team, VehiclePart part)
        {
            if (Mine(team)) Announce($"{PartName(part)} DESTROYED", PartEffect(part), 2);
        }

        public void OnPickup(int team, PickupType t)
        {
            if (Mine(team)) Prompt(t switch
            {
                PickupType.Nitro => "+ NITRO", PickupType.Repair => "+ REPAIR KIT", PickupType.Ammo => "+ AMMO",
                PickupType.Armor => "+ ARMOR PLATE", PickupType.EMP => "+ EMP (shooter: Q)", _ => "+ MINE (shooter: E)"
            });
        }

        void Prompt(string text, float time = 1.6f) { _prompt.text = text; _promptUntil = Time.time + time; }

        public void ShowHitMarker(bool crew)
        {
            _hitUntil = Time.time + .12f; _hitMarker.EnableInClassList("hit-crew", crew); Fx.Sound2D("HitMarker", .35f, crew ? 1.35f : 1);
        }

        static string PartName(VehiclePart p) => p switch
        {
            VehiclePart.FrontTires => "FRONT TIRES", VehiclePart.RearTires => "REAR TIRES", VehiclePart.FuelTank => "FUEL TANK", _ => p.ToString().ToUpper()
        };

        static string PartEffect(VehiclePart p) => p switch
        {
            VehiclePart.Engine => "Acceleration and top speed reduced", VehiclePart.FrontTires => "Steering damaged", VehiclePart.RearTires => "Traction lost",
            VehiclePart.Turret => "Turret slow and inaccurate", VehiclePart.Armor => "Taking more damage", _ => "On fire! Find a repair kit"
        };

        // ---------------------------------------------------------------- per frame
        void Update()
        {
            if (_root == null) return;
            var m = MatchManager.I; var me = PlayerSession.Local;
            bool online = m && m.IsSpawned;
            var phase = online ? m.Phase.Value : MatchPhase.Lobby;
            bool lobby = online && phase is MatchPhase.Lobby or MatchPhase.Preparation;
            bool race = online && phase is >= MatchPhase.Countdown and <= MatchPhase.Finished;
            if (online) _connecting = false;
            Show(_menu, !online); Show(_lobby, lobby && online); Show(_hud, race); Show(_results, online && phase == MatchPhase.Results);
            if (_connecting) _menuError.text = "Connecting...";
            if (race && LocalInput.Pause.WasPressedThisFrame()) SetPaused(!_paused);

            Show(_announce, Time.time < _announceUntil && race); Show(_sub, Time.time < _announceUntil && race);
            for (int i = _feed.Count - 1; i >= 0; i--) if (Time.time > _feed[i].until) { _feed[i].label.RemoveFromHierarchy(); _feed.RemoveAt(i); }
            if (!online) return;
            if (lobby) UpdateLobby(m, me, phase);
            else if (race) UpdateHud(m, me, phase);
            else if (phase == MatchPhase.Results) UpdateResults(m, me);
        }

        void UpdateLobby(MatchManager m, PlayerSession me, MatchPhase phase)
        {
            bool prep = phase == MatchPhase.Preparation;
            _lobbyInfo.text = prep ? $"LOADOUT SELECTION   {Mathf.CeilToInt(m.PhaseTimeLeft)}" : "CHOOSE A TEAM AND A SEAT   Empty seats are filled by bots";
            var start = Q<Button>("startButton");
            Show(start, !prep && me);
            if (me) start.text = m.HostStarts.Value && me.IsServer ? "START RACE" : me.Ready.Value ? "READY  (waiting)" : m.HostStarts.Value ? "READY" : "READY UP";
            var key = string.Join(";", PlayerSession.All.Select(s => $"{s.OwnerClientId}{s.PlayerName.Value}{s.Team.Value}{s.Seat.Value}{s.Ready.Value}")) + prep;
            if (key == _lobbyKey) return;
            _lobbyKey = key;
            _teams.Clear();
            for (int t = 0; t < GameConfig.I.Teams; t++)
            {
                var card = new VisualElement(); card.AddToClassList("team-card");
                if (Mine(t)) card.AddToClassList("team-mine");
                var head = new Label(Teams.Hud(t, Teams.Names[t])); head.AddToClassList("team-name"); card.Add(head);
                for (int s = 0; s < 3; s++)
                {
                    int team = t; var seat = (SeatRole)s;
                    var who = PlayerSession.At(t, seat);
                    var b = new Button { text = $"<size=11>{SeatNames[s]}</size>\n{(who ? who.PlayerName.Value.ToString() + (who.Ready.Value ? "  <color=#8FD36B>ready</color>" : "") : "<color=#8A8178>bot</color>")}" };
                    b.AddToClassList("seat");
                    if (who) b.AddToClassList("seat-taken");
                    if (who && who == me) b.AddToClassList("seat-mine");
                    b.SetEnabled(!prep || who);
                    b.clicked += () => { Fx.Sound2D("UIClick", .5f); if (PlayerSession.Local) PlayerSession.Local.RequestSeatRpc(team, seat); };
                    card.Add(b);
                }
                _teams.Add(card);
            }
        }

        void Fill(string id, float k) => Q<VisualElement>(id).style.width = Length.Percent(Mathf.Clamp01(k) * 100);

        void UpdateHud(MatchManager m, PlayerSession me, MatchPhase phase)
        {
            var rig = SeatCameraRig.I;
            var v = rig.Watched;
            if (phase == MatchPhase.Countdown)
            {
                int n = Mathf.CeilToInt(m.PhaseTimeLeft);
                if (n != _lastCount && n > 0) { _lastCount = n; Announce(n.ToString(), me && me.Seat.Value >= 0 ? "You are the " + SeatNames[me.Seat.Value] : "", 1.1f); Fx.Sound2D("CountBeep", .6f); }
            }
            _map.MarkDirtyRepaint();
            Show(_prompt, Time.time < _promptUntil); Show(_hitMarker, Time.time < _hitUntil);
            if (!v || !v.IsSpawned) return;

            var row = Row(m, v.Team.Value);
            L("place").text = row.Place.ToString(); L("placeOf").text = "/ " + m.Standings.Count;
            float t = phase == MatchPhase.Countdown ? 0 : m.RaceTime;
            L("raceTime").text = $"{(int)t / 60}:{t % 60:00.0}";
            L("raceInfo").text = $"CHECKPOINT {Mathf.Min(row.NextCheckpoint, RaceTrack.I.FinishIndex)} / {RaceTrack.I.FinishIndex}     KILLS {row.Kills}";
            L("standings").text = string.Join("\n", Sorted(m).Take(8).Select(r => (r.Eliminated ? "<color=#6b625a><s>" : "") + $"{r.Place}  {(r.Eliminated ? Teams.Names[r.Team] : Teams.Hud(r.Team, Teams.Names[r.Team]))}" + (r.Eliminated ? "</s></color>" : "")));

            L("speed").text = Mathf.RoundToInt(Mathf.Abs(v.ForwardSpeed) * 3.6f).ToString();
            Fill("hullFill", v.Health.Hull.Value); Fill("nitroFill", v.Nitro.Amount.Value / GameConfig.I.NitroCapacity);
            Q<VisualElement>("nitroFill").EnableInClassList("nitro-on", v.Nitro.Active.Value);
            L("hullText").text = v.Health.IsCritical ? "CRITICAL" : v.Items.EmpActive ? "SYSTEMS DOWN" : v.Health.ArmorBoost.Value ? "ARMOR PLATED" : "HULL";
            var parts = v.Health.Parts.Value;
            for (int i = 0; i < VehicleHealth.PartCount; i++)
            {
                var e = Q<VisualElement>("part" + i);
                e.EnableInClassList("part-hurt", parts[i] is > 0 and < 50); e.EnableInClassList("part-dead", parts[i] == 0);
            }
            for (int i = 0; i < 3; i++)
            {
                var c = v.Crew.Get((SeatRole)i); var who = v.Crew.Occupant((SeatRole)i);
                L("crewName" + i).text = $"{SeatNames[i]}  <color=#9d9285>{(who ? who.PlayerName.Value.ToString() : "bot")}</color>";
                bool down = c.State is CrewState.Downed or CrewState.Reviving;
                Fill("crewFill" + i, c.State == CrewState.Reviving ? c.ReviveProgress / 100f : down ? Bleed(m, c) / GameConfig.I.DownedDuration : c.Health / 100f);
                Q<VisualElement>("crewFill" + i).EnableInClassList("crew-down", down);
                L("crewState" + i).text = c.State switch { CrewState.Downed => "DOWN", CrewState.Reviving => "REVIVING", CrewState.Active => c.Health.ToString(), _ => "DEAD" };
            }

            bool mineSeat = me && !rig.Spectating && me.Seat.Value >= 0;
            var role = me ? me.Role : SeatRole.Driver;
            bool shooter = mineSeat && role != SeatRole.Driver;
            Show(_crosshair, shooter && v.Crew.IsActive(role));
            Show(Q<VisualElement>("weaponPanel"), shooter);
            Show(Q<VisualElement>("itemRow"), v.Items.Emps.Value + v.Items.Mines.Value > 0);
            L("items").text = $"EMP {v.Items.Emps.Value}     MINE {v.Items.Mines.Value}";
            L("hint").text = rig.Spectating ? "SPECTATING " + Teams.Names[v.Team.Value] : mineSeat ? SeatHints[(int)role] : "";
            if (shooter)
            {
                var w = role == SeatRole.Gunner ? v.Weapons.Gunner.Value : v.Weapons.Shooter.Value;
                L("weaponName").text = GameConfig.I.Weapon(w.Weapon).DisplayName.ToUpper();
                L("ammo").text = w.Reloading ? "RELOADING" : w.Overheated ? "OVERHEAT" : w.Magazine.ToString();
                L("reserve").text = w.Reloading || w.Overheated ? "" : "/ " + w.Reserve;
                Fill("heatFill", w.Heat / 100f); Show(Q<VisualElement>("heatBar"), GameConfig.I.Weapon(w.Weapon).HeatPerShot > 0);
                // Red when the turret cannot reach what the player is looking at
                bool blocked = role == SeatRole.Gunner && Mathf.Abs(v.Weapons.LocalAngles(v.Weapons.TurretGun, rig.AimPoint).x) > v.Spec.TurretYawLimit;
                _crosshair.EnableInClassList("crosshair-blocked", blocked);
            }

            var myState = mineSeat ? v.Crew.Get(role) : default;
            bool isDown = mineSeat && myState.State is CrewState.Downed or CrewState.Reviving;
            Show(_downed, isDown);
            if (isDown) L("downedText").text = myState.State == CrewState.Reviving ? $"BEING REVIVED  {myState.ReviveProgress}%" : $"DOWN   bleeding out in {Mathf.CeilToInt(Bleed(m, myState))}";
            else if (mineSeat && v.Crew.FindDowned(role) is >= 0 and var d && Time.time > _promptUntil - .2f)
                Prompt(v.Crew.Get((SeatRole)d).State == CrewState.Reviving ? $"REVIVING  {v.Crew.Get((SeatRole)d).ReviveProgress}%" : $"HOLD F TO REVIVE {SeatNames[d]}", .3f);
            Markers(m, v, row);
        }

        static float Bleed(MatchManager m, CrewNet c) => Mathf.Max(0, c.BleedOutAt - (float)m.NetworkManager.ServerTime.Time);

        static TeamNet Row(MatchManager m, int team)
        {
            foreach (var r in m.Standings) if (r.Team == team) return r;
            return default;
        }

        static List<TeamNet> Sorted(MatchManager m)
        {
            var l = new List<TeamNet>();
            foreach (var r in m.Standings) l.Add(r);
            l.Sort((a, b) => a.Place.CompareTo(b.Place));
            return l;
        }

        void Markers(MatchManager m, TeamVehicle mine, TeamNet row)
        {
            var cam = Camera.main;
            if (!cam || _root.panel == null) return;
            foreach (var v in TeamVehicle.All)
            {
                if (!_enemy.TryGetValue(v, out var k))
                {
                    k = new Marker { Root = new VisualElement { pickingMode = PickingMode.Ignore }, Name = new Label(Teams.Hud(v.Team.Value, Teams.Names[v.Team.Value])), Bar = new VisualElement() };
                    k.Root.AddToClassList("marker"); k.Name.AddToClassList("marker-name");
                    var bg = new VisualElement(); bg.AddToClassList("marker-bar"); k.Bar.AddToClassList("marker-fill"); bg.Add(k.Bar);
                    k.Root.Add(k.Name); k.Root.Add(bg); _markers.Add(k.Root); _enemy[v] = k;
                }
                var p = v.transform.position + Vector3.up * 3.6f;
                bool on = v != mine && !v.Health.IsDestroyed && Vector3.Distance(p, cam.transform.position) < 140 && Place(k.Root, p, cam, false);
                Show(k.Root, on);
                if (on) k.Bar.style.width = Length.Percent(v.Health.Hull.Value * 100);
            }
            if (row.NextCheckpoint > RaceTrack.I.FinishIndex) { Show(_goal, false); return; }
            var cp = RaceTrack.I.Checkpoints[row.NextCheckpoint].transform.position + Vector3.up * 11;
            Show(_goal, Place(_goal, cp, cam, true));
            _goalText.text = $"{(row.NextCheckpoint == RaceTrack.I.FinishIndex ? "FINISH" : "CHECKPOINT")}\n{Vector3.Distance(cp, mine.transform.position):0} m";
        }

        /// Moves an element over a world point; optionally clamps it to the screen edge.
        bool Place(VisualElement e, Vector3 world, Camera cam, bool clamp)
        {
            var s = cam.WorldToViewportPoint(world);
            if (s.z < 0) { if (!clamp) return false; s.x = 1 - s.x; s.y = .5f; s.x = s.x < .5f ? .06f : .94f; }
            if (!clamp && (s.x < 0 || s.x > 1 || s.y < 0 || s.y > 1)) return false;
            if (clamp) { s.x = Mathf.Clamp(s.x, .06f, .94f); s.y = Mathf.Clamp(s.y, .12f, .9f); }
            var size = _markers.layout.size;
            e.style.translate = new Translate(s.x * size.x, (1 - s.y) * size.y);
            return true;
        }

        void UpdateResults(MatchManager m, PlayerSession me)
        {
            L("resultsTimer").text = $"Back to the lobby in {Mathf.CeilToInt(m.PhaseTimeLeft)}";
            Show(Q<Button>("resultsAgain"), m.IsServer);
            var rows = Sorted(m);
            var key = string.Join(";", rows.Select(r => $"{r.Team}{r.Place}{r.Kills}"));
            if (key == _resultsKey) return;
            _resultsKey = key;
            int w = m.Winner.Value;
            L("resultsTitle").text = w < 0 ? "NO SURVIVORS" : Mine(w) ? "VICTORY" : Teams.Names[w] + " WIN";
            var host = Q<VisualElement>("resultsRows"); host.Clear();
            foreach (var r in rows)
            {
                var line = new VisualElement(); line.AddToClassList("result-row");
                if (Mine(r.Team)) line.AddToClassList("result-mine");
                foreach (var (text, cls) in new[]
                         {
                             (r.Place.ToString(), "result-place"), (Teams.Hud(r.Team, Teams.Names[r.Team]), "result-team"), (r.Class.ToString().ToUpper(), "result-cell"),
                             (r.Finished ? "FINISHED" : r.Eliminated ? "ELIMINATED" : $"{r.Progress / RaceTrack.I.Checkpoints.Length * 100:0}% of course", "result-cell"), ($"{r.Kills} kills", "result-cell")
                         })
                {
                    var l = new Label(text); l.AddToClassList(cls); line.Add(l);
                }
                host.Add(line);
            }
        }
    }
}