using System;
using System.Collections.Generic;
using System.Text;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace RoadRage
{
    /// Starts and joins matches, approves connections, and gives returning players their old seat back.
    ///
    /// Command line:
    ///   -server [-port 7777] [-minPlayers 1]        dedicated server
    ///   -join 192.168.1.5 [-port 7777] [-name X] [-team 0..7] [-seat driver|gunner|shooter] [-ready]
    ///   -host public|private [-map 0..11]          open a room; the log shows its code
    ///   -code 123456                                join a room by its code
    ///   -race [-map 0..11] [-speed 4]               start a solo race at once (map tests)
    ///   -autopilot                                   the client holds the road by itself (load tests)
    [RequireComponent(typeof(NetworkManager))]
    public class ConnectionManager : MonoBehaviour
    {
        public static ConnectionManager I { get; private set; }
        public const ushort DefaultPort = 7777;

        [Serializable] class Payload { public string Id, Name, Version, Code; }

        class Record { public int Team = -1, Seat = -1, Vehicle, Weapon; public float LeftAt = -1; public ulong Client; public string Name; }

        public string LastError { get; private set; } = "";
        public event Action Stopped;

        NetworkManager _net;
        readonly Dictionary<string, Record> _records = new();
        readonly Dictionary<ulong, string> _idOfClient = new();
        SeatRole? _soloSeat;
        VehicleClass _soloVehicle;
        WeaponId _soloWeapon;
        string _code = "";      // code of the room we host or join

        public bool Stopping => _net.ShutdownInProgress;
        public static string CleanName => Clean(Arg("-name") ?? PlayerName);

        public static string PlayerName
        {
            get => PlayerPrefs.GetString("rr.name", "Raider" + UnityEngine.Random.Range(100, 999));
            set => PlayerPrefs.SetString("rr.name", value);
        }

        static string PlayerId
        {
            get
            {
                var id = Arg("-id");
                if (id != null) return id;
                id = PlayerPrefs.GetString("rr.id", "");
                if (id == "") PlayerPrefs.SetString("rr.id", id = Guid.NewGuid().ToString("N"));
                return id;
            }
        }

        void Awake()
        {
            I = this;
            _net = GetComponent<NetworkManager>();
        }

        void Start()
        {
            _net.ConnectionApprovalCallback = Approve;
            _net.OnServerStarted += KeepMapsLocal; _net.OnClientStarted += KeepMapsLocal;
            _net.OnClientStopped += OnStopped;
            _net.OnServerStopped += _ => { _records.Clear(); _idOfClient.Clear(); };
            Application.runInBackground = true;
            if (float.TryParse(Arg("-speed"), out float speed)) Time.timeScale = Mathf.Clamp(speed, .1f, 8);
            if (Has("-server")) StartDedicated();
            else if (Has("-race")) StartSolo(SeatRole.Driver, VehicleClass.Warrior, WeaponId.AssaultRifle);
            else if (Arg("-join") is { } ip) Join(ip, PortArg());
            else if (Arg("-host") is { } kind) Rooms.I.Create(kind == "public");
            else if (Arg("-code") is { } code) Rooms.I.JoinCode(code);
        }

        void OnDestroy() { if (I == this) I = null; }

        // ---- entry points ----
        public bool StartSolo(SeatRole seat, VehicleClass vehicle, WeaponId weapon)
        {
            _soloSeat = seat; _soloVehicle = vehicle; _soloWeapon = weapon; _code = "";
            return StartHost(0, "127.0.0.1");
        }

        public bool StartHost(ushort port = DefaultPort, string listen = "0.0.0.0")
        {
            Configure("127.0.0.1", port, listen);
            LastError = "";
            if (_net.StartHost()) return true;
            LastError = $"Could not open port {port}. Is another match running on this computer?";
            return false;
        }

        /// Called before a room starts or is joined: sets what we send with the connection.
        public void PrepareRoom(string code)
        {
            _soloSeat = null; _code = code; LastError = "";
            SetPayload();
        }

        /// First free UDP port from 7777 up, so several rooms can run on one computer.
        public static ushort FreePort()
        {
            var used = new HashSet<int>();
            foreach (var e in System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners()) used.Add(e.Port);
            ushort p = PortArg();
            while (used.Contains(p) && p < DefaultPort + 200) p++;
            return p;
        }

        /// Maps are loaded by MapLoader on every machine; Netcode only looks after the Main scene.
        void KeepMapsLocal() => _net.SceneManager.VerifySceneBeforeLoading = (_, scene, _) => scene == "Main";

        public bool Join(string address, ushort port = DefaultPort, string code = "")
        {
            _soloSeat = null; _code = code ?? "";
            LastError = "";
            address = address.Trim();
            if (address.Equals("localhost", StringComparison.OrdinalIgnoreCase)) address = "127.0.0.1";
            if (!System.Net.IPAddress.TryParse(address, out _)) { LastError = "Enter the host's IP address, for example 192.168.1.20"; return false; }
            Configure(address, port, null);
            if (_net.StartClient()) return true;
            LastError = "Could not start the connection.";
            return false;
        }

        void StartDedicated()
        {
            Application.targetFrameRate = 60;
            Configure("127.0.0.1", PortArg(), Arg("-listen") ?? "0.0.0.0");
            bool ok = _net.StartServer();
            if (ok) Rooms.I.Announce(PortArg(), Arg("-listen") ?? "0.0.0.0");
            Debug.Log(ok ? $"[Server] Listening on port {PortArg()}" : "[Server] Failed to start");
            if (ok && int.TryParse(Arg("-minPlayers"), out int n)) MatchManager.I.MinPlayers = n;
        }

        public void Leave()
        {
            _soloSeat = null;
            if (_net.IsListening) _net.Shutdown();
        }

        void Configure(string address, ushort port, string listen)
        {
            var t = GetComponent<UnityTransport>();
            t.DisconnectTimeoutMS = 10000;
            t.SetConnectionData(address, port, listen);
            SetPayload();
        }

        void SetPayload()
        {
            _net.NetworkConfig.ConnectionData = Encoding.UTF8.GetBytes(JsonUtility.ToJson(new Payload
            {
                Id = PlayerId, Name = Arg("-name") ?? PlayerName, Version = Application.version, Code = _code
            }));
        }

        // ---- server side ----
        void Approve(NetworkManager.ConnectionApprovalRequest req, NetworkManager.ConnectionApprovalResponse res)
        {
            res.CreatePlayerObject = true;
            res.Approved = false;
            Payload p = null;
            if (req.Payload.Length is > 0 and < 1024)
                try { p = JsonUtility.FromJson<Payload>(Encoding.UTF8.GetString(req.Payload)); } catch (ArgumentException) { }
            if (p == null || string.IsNullOrEmpty(p.Id)) { res.Reason = "Bad connection request."; return; }
            if (p.Version != Application.version) { res.Reason = $"Version mismatch: the server runs {Application.version}."; return; }

            if (req.ClientNetworkId != NetworkManager.ServerClientId && Rooms.I.Code != "" && !Rooms.I.IsPublic && p.Code != Rooms.I.Code) { res.Reason = "This room is private. Join it with its 6-digit code."; return; }

            // Two windows on one computer share an id; keep them apart
            string id = p.Id;
            for (int k = 2; _records.TryGetValue(id, out var used) && used.LeftAt < 0; k++) id = p.Id + "#" + k;

            var phase = MatchManager.I && MatchManager.I.IsSpawned ? MatchManager.I.Phase.Value : MatchPhase.Lobby;
            if (phase != MatchPhase.Lobby && !_records.ContainsKey(id) && _records.TryGetValue(p.Id, out var stale))
            {
                // Same player again mid-race: their game crashed and the old connection has not timed out yet
                id = p.Id;
                _net.DisconnectClient(stale.Client);
            }
            bool returning = _records.TryGetValue(id, out var rec) && rec.LeftAt >= 0 && Time.realtimeSinceStartup - rec.LeftAt < GameConfig.I.ReconnectWindow;
            if (!returning && phase != MatchPhase.Lobby) { res.Reason = "A race is in progress. Try again when it ends."; return; }
            if (_net.ConnectedClientsIds.Count >= GameConfig.I.Teams * 3) { res.Reason = "The match is full."; return; }

            if (!returning) _records[id] = rec = new Record();
            rec.LeftAt = -1; rec.Client = req.ClientNetworkId;
            rec.Name = Clean(p.Name);
            _idOfClient[req.ClientNetworkId] = id;
            res.Approved = true;
        }

        static string Clean(string s)
        {
            var b = new StringBuilder();
            foreach (char c in s ?? "") if (char.IsLetterOrDigit(c) || c is ' ' or '_' or '-') b.Append(c);
            var t = b.ToString().Trim();
            return t.Length == 0 ? "Raider" : t.Length > 14 ? t[..14] : t;
        }

        public void OnSessionSpawned(PlayerSession s)
        {
            if (!_idOfClient.TryGetValue(s.OwnerClientId, out var id)) return;
            var rec = _records[id];
            s.PlayerName.Value = rec.Name;
            if (rec.Team >= 0)
            {
                s.VehicleChoice.Value = rec.Vehicle; s.WeaponChoice.Value = rec.Weapon;
                if (s.TrySeat(rec.Team, (SeatRole)rec.Seat)) Debug.Log($"[Server] {rec.Name} is back in team {rec.Team} as {(SeatRole)rec.Seat}");
            }
            if (_soloSeat is { } seat && s.IsOwner)
            {
                s.VehicleChoice.Value = (int)_soloVehicle; s.WeaponChoice.Value = (int)_soloWeapon;
                s.TrySeat(0, seat);
                StartCoroutine(StartSoloMatch());
            }
        }

        /// Client side: applies -team, -seat and -ready once our session exists.
        public void OnLocalSession(PlayerSession s)
        {
            if (int.TryParse(Arg("-team"), out int team) && Enum.TryParse(Arg("-seat"), true, out SeatRole seat)) s.RequestSeatRpc(team, seat);
            if (Has("-ready")) s.SetReadyRpc(true);
        }

        System.Collections.IEnumerator StartSoloMatch()
        {
            while (!MatchManager.I || !MatchManager.I.IsSpawned) yield return null;
            yield return null;
            MatchManager.I.BeginPreparation(true);
        }

        public void OnSessionLeft(PlayerSession s)
        {
            if (!_idOfClient.Remove(s.OwnerClientId, out var id) || !_records.TryGetValue(id, out var rec)) return;
            rec.Team = s.Team.Value; rec.Seat = s.Seat.Value; rec.Vehicle = s.VehicleChoice.Value; rec.Weapon = s.WeaponChoice.Value;
            rec.LeftAt = Time.realtimeSinceStartup;
            Debug.Log($"[Server] {rec.Name} left; a bot takes the seat");
        }

        void OnStopped(bool wasHost)
        {
            _code = "";
            if (!wasHost && string.IsNullOrEmpty(LastError))
                LastError = string.IsNullOrEmpty(_net.DisconnectReason) ? "Connection to the match was lost." : _net.DisconnectReason;
            if (!wasHost) Debug.Log("[Client] Disconnected: " + LastError);
            Stopped?.Invoke();
        }

        // ---- command line ----
        public static bool Has(string flag) => Array.IndexOf(Environment.GetCommandLineArgs(), flag) >= 0;

        public static string Arg(string flag)
        {
            var a = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(a, flag);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
        }

        static ushort PortArg() => ushort.TryParse(Arg("-port"), out var p) ? p : DefaultPort;
    }
}