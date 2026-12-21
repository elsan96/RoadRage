using System;
using System.Collections.Generic;
using System.Net;
using UnityEngine;

namespace RoadRage
{
    public struct RoomInfo
    {
        public string Id, Name, Code, Address, Version;
        public ushort Port;
        public int Map, Players, Max;
        public bool Racing, Online;
        public float Seen;
    }

    /// Public and private rooms. Every room has a random 6-digit code; private rooms are never listed.
    /// Rooms are on the internet when the project is linked to Unity Cloud, and on the local network otherwise.
    public class Rooms : MonoBehaviour
    {
        public static Rooms I { get; private set; }

        public readonly List<RoomInfo> Found = new();
        public event Action Changed;

        /// The room this machine hosts.
        public string Code { get; private set; } = "";
        public bool IsPublic { get; private set; }
        public bool Busy { get; private set; }
        public string Status { get; private set; } = "";
        public static bool Online => OnlineRooms.Linked;

        readonly LanRooms _lan = new();
        readonly OnlineRooms _online = new();
        string _seeking;
        float _seekUntil, _nextPublish, _asked;
        bool _hosting;
        ushort _port;

        void Awake() => I = this;
        void OnDestroy() { _lan.Dispose(); if (I == this) I = null; }
        void Start() => ConnectionManager.I.Stopped += Close;

        public static bool IsCode(string s) => s is { Length: 6 } && int.TryParse(s, System.Globalization.NumberStyles.None, null, out _);

        static string NewCode()
        {
            // Not guessable from the clock: private rooms depend on it
            using var rng = System.Security.Cryptography.RandomNumberGenerator.Create();
            var b = new byte[4];
            uint v;
            do { rng.GetBytes(b); v = BitConverter.ToUInt32(b, 0); } while (v >= 4294000000u);
            return (v % 1000000).ToString("000000");
        }

        RoomInfo Mine()
        {
            var m = MatchManager.I; bool up = m && m.IsSpawned;
            return new RoomInfo
            {
                Name = ConnectionManager.Has("-server") ? "Dedicated server" : ConnectionManager.CleanName + "'s room", Code = Code, Port = _port, Map = up ? m.Map.Value : MapLoader.Preferred,
                Players = up ? Mathf.Max(1, PlayerSession.All.Count) : 1, Max = GameConfig.I.Teams * 3, Racing = up && m.Phase.Value != MatchPhase.Lobby
            };
        }

        // ---- hosting ----
        public async void Create(bool isPublic)
        {
            if (Busy) return;
            Busy = true; Say("Creating the room...");
            IsPublic = isPublic;
            string problem = "";
            try
            {
                if (Online)
                    try
                    {
                        for (int i = 0; i < 4 && !_hosting; i++)
                        {
                            Code = NewCode();
                            ConnectionManager.I.PrepareRoom(Code);
                            _hosting = await _online.Create(Mine(), isPublic);
                        }
                    }
                    catch (Exception e) { problem = e.Message; Debug.LogWarning("[Room] Online room failed: " + e.Message); ConnectionManager.I.Leave(); }
                if (!_hosting)
                {
                    while (ConnectionManager.I.Stopping) await Awaitable.NextFrameAsync();
                    Code = NewCode();
                    string listen = ConnectionManager.Arg("-listen") ?? "0.0.0.0";
                    ConnectionManager.I.PrepareRoom(Code);
                    _hosting = ConnectionManager.I.StartHost(_port = ConnectionManager.FreePort(), listen);
                    if (_hosting) _lan.StartHosting(IPAddress.Parse(listen));
                    else problem = ConnectionManager.I.LastError;
                }
                if (_hosting) Debug.Log($"[Room] {(isPublic ? "Public" : "Private")} room {Code} is open");
            }
            finally { Busy = false; Say(_hosting ? "" : problem); }
        }

        /// Dedicated servers list themselves on the local network.
        public void Announce(ushort port, string listen)
        {
            Code = NewCode(); IsPublic = true; _port = port; _hosting = true;
            _lan.StartHosting(IPAddress.Parse(listen));
            Debug.Log($"[Room] Public room {Code} is open");
        }

        void Close()
        {
            _hosting = false; Code = "";
            _lan.StopHosting(); _online.Leave();
            Changed?.Invoke();
        }

        // ---- finding ----
        public async void Refresh()
        {
            // Drop rooms that did not answer the previous round
            if (Found.RemoveAll(r => r.Seen < _asked) > 0) Changed?.Invoke();
            _asked = Time.realtimeSinceStartup;
            _lan.Ask(null);
            if (!Online) return;
            try { foreach (var r in await _online.List()) Add(r); }
            catch (Exception e) { Say("Online rooms are unavailable: " + e.Message); }
        }

        void Add(RoomInfo r)
        {
            if (r.Version != Application.version) return;
            r.Seen = Time.realtimeSinceStartup;
            int at = Found.FindIndex(x => x.Id == r.Id);
            // The same room can answer on several addresses; one on this computer is best
            if (at < 0) Found.Add(r); else if (r.Address == "127.0.0.1") Found[at] = r; else { r.Address = Found[at].Address; Found[at] = r; }
            Changed?.Invoke();
        }

        public void JoinCode(string code)
        {
            if (Busy) return;
            code = (code ?? "").Trim();
            if (!IsCode(code)) { Say("A room code is 6 digits."); return; }
            Busy = true; Say("Looking for room " + code + "...");
            _seeking = code; _seekUntil = Time.realtimeSinceStartup + 1.5f;
            _lan.Ask(code);
        }

        public void Join(RoomInfo r)
        {
            if (Busy) return;
            if (r.Online) JoinOnline(r.Code);
            else { Say("Connecting..."); Finish(ConnectionManager.I.Join(r.Address, r.Port, r.Code)); }
        }

        async void JoinOnline(string code)
        {
            Busy = true; Say("Connecting...");
            try { ConnectionManager.I.PrepareRoom(code); await _online.Join(code); Say(""); }
            catch (Exception e) { Debug.LogWarning("[Room] " + e.Message); Say("There is no open room with this code."); }
            finally { Busy = false; }
        }

        void Finish(bool ok) { Busy = false; if (!ok) Say(ConnectionManager.I.LastError); }

        void Say(string text) { Status = text; Changed?.Invoke(); }

        void Update()
        {
            _lan.Poll(Mine, IsPublic, r =>
            {
                if (_seeking == null) { Add(r); return; }
                if (r.Code != _seeking) return;
                _seeking = null;
                Debug.Log($"[Room] Found {r.Code} at {r.Address}:{r.Port}");
                Say("Connecting...");
                Finish(ConnectionManager.I.Join(r.Address, r.Port, r.Code));
            });
            if (_seeking != null && Time.realtimeSinceStartup > _seekUntil)
            {
                string code = _seeking; _seeking = null; Busy = false;
                if (Online) JoinOnline(code); else { Say("There is no open room with this code on this network."); Debug.Log("[Room] No room with code " + code); }
            }
            if (_hosting && Online && Time.realtimeSinceStartup > _nextPublish) { _nextPublish = Time.realtimeSinceStartup + 2; _online.Publish(Mine()); }
        }
    }
}