using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;

namespace RoadRage
{
    /// Internet rooms on Unity Multiplayer Services: Lobby for the list, Relay for the connection, so nobody opens ports.
    /// Works once the project is linked to Unity Cloud (Project Settings > Services).
    public class OnlineRooms
    {
        const string MapKey = "map", RacingKey = "racing", CodeKey = "code", VersionKey = "version";

        public static bool Linked => !string.IsNullOrEmpty(Application.cloudProjectId);

        ISession _session;
        string _saved = "";
        bool _saving;

        static string IdOf(string code) => "rr-" + code;

        static async Task SignIn()
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                // Two copies on one computer need separate sign-ins; -id tells them apart
                var options = new InitializationOptions();
                if (ConnectionManager.Arg("-id") is { } id) options.SetProfile(id);
                await UnityServices.InitializeAsync(options);
            }
            if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }

        static SessionProperty Text(string v) => new(v);

        /// Creates the room and starts hosting through Relay. False when the code is already in use.
        public async Task<bool> Create(RoomInfo room, bool isPublic)
        {
            await SignIn();
            var options = new SessionOptions
            {
                Name = room.Name, MaxPlayers = room.Max, IsPrivate = !isPublic,
                SessionProperties = new Dictionary<string, SessionProperty>
                {
                    [MapKey] = Text(room.Map.ToString()), [RacingKey] = Text("0"), [VersionKey] = Text(Application.version),
                    // The code of a private room is never published
                    [CodeKey] = Text(isPublic ? room.Code : "")
                }
            }.WithRelayNetwork();
            var s = await MultiplayerService.Instance.CreateOrJoinSessionAsync(IdOf(room.Code), options);
            if (!s.IsHost) { await s.LeaveAsync(); return false; }
            _session = s; _saved = "";
            return true;
        }

        public async Task<List<RoomInfo>> List()
        {
            await SignIn();
            var found = await MultiplayerService.Instance.QuerySessionsAsync(new QuerySessionsOptions { Count = 50 });
            var list = new List<RoomInfo>();
            foreach (var s in found.Sessions)
            {
                string Get(string k) => s.Properties != null && s.Properties.TryGetValue(k, out var p) ? p.Value : "";
                int.TryParse(Get(MapKey), out int map);
                list.Add(new RoomInfo { Id = s.Id, Online = true, Name = s.Name, Code = Get(CodeKey), Map = MapCatalog.Wrap(map), Players = s.MaxPlayers - s.AvailableSlots, Max = s.MaxPlayers, Racing = Get(RacingKey) == "1", Version = Get(VersionKey) });
            }
            return list;
        }

        /// Joining the session also starts the client through Relay.
        public async Task Join(string code)
        {
            await SignIn();
            _session = await MultiplayerService.Instance.JoinSessionByIdAsync(IdOf(code));
        }

        /// Keeps the listing of our own room current.
        public async void Publish(RoomInfo room)
        {
            string now = room.Map + (room.Racing ? "r" : "");
            if (_saving || _session is not { IsHost: true } || now == _saved) return;
            _saving = true;
            try
            {
                var host = _session.AsHost();
                host.SetProperty(MapKey, Text(room.Map.ToString())); host.SetProperty(RacingKey, Text(room.Racing ? "1" : "0"));
                await host.SavePropertiesAsync();
                _saved = now;
            }
            catch (Exception e) { Debug.LogWarning("[Room] Could not update the listing: " + e.Message); _saved = now; }
            finally { _saving = false; }
        }

        public async void Leave()
        {
            var s = _session; _session = null;
            if (s == null) return;
            try { await s.LeaveAsync(); } catch (Exception e) { Debug.LogWarning("[Room] " + e.Message); }
        }
    }
}