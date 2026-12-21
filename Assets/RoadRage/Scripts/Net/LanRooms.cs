using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace RoadRage
{
    /// Room discovery on the local network over UDP broadcast. Public rooms answer everyone;
    /// a private room only answers whoever already knows its code.
    public class LanRooms : IDisposable
    {
        const int FirstPort = 47770, Ports = 8;
        const string App = "ROADRAGE1";

        [Serializable]
        class Message
        {
            public string App, Kind, Code, Id, Name, Version;
            public int Port, Map, Players, Max;
            public bool Racing;
        }

        UdpClient _host, _query;
        string _wantCode;
        readonly string _id = Guid.NewGuid().ToString("N");
        int _wrong; float _wrongReset;

        public void StartHosting(IPAddress bind)
        {
            StopHosting();
            for (int p = FirstPort; p < FirstPort + Ports && _host == null; p++)
                try { _host = new UdpClient(new IPEndPoint(bind, p)); Quiet(_host); } catch (SocketException) { }
            if (_host == null) Debug.LogWarning("[Room] No free discovery port; the room will not show up in lists");
        }

        public void StopHosting() { _host?.Close(); _host = null; }

        /// Asks the network for rooms. With a code, only the room with that code answers.
        public void Ask(string code)
        {
            _query?.Close();
            _query = new UdpClient(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true }; Quiet(_query);
            _wantCode = code;
            var data = Pack(new Message { App = App, Kind = code == null ? "list" : "code", Code = code });
            var targets = new List<IPAddress> { IPAddress.Loopback };
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var a in nic.GetIPProperties().UnicastAddresses)
                {
                    if (a.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    byte[] ip = a.Address.GetAddressBytes(), mask = a.IPv4Mask.GetAddressBytes();
                    for (int i = 0; i < 4; i++) ip[i] |= (byte)~mask[i];
                    targets.Add(new IPAddress(ip));
                }
            }
            foreach (var t in targets)
                for (int p = 0; p < Ports; p++)
                    try { _query.Send(data, data.Length, new IPEndPoint(t, FirstPort + p)); } catch (SocketException) { }
        }

        public void Poll(Func<RoomInfo> mine, bool isPublic, Action<RoomInfo> found)
        {
            while (Receive(_host, out var m, out var from))
            {
                if (m.Kind == "code" && !Allowed(m.Code, mine().Code)) continue;
                if (m.Kind == "list" && !isPublic || m.Kind is not ("list" or "code")) continue;
                var r = mine();
                var data = Pack(new Message { App = App, Kind = "room", Id = _id, Name = r.Name, Version = Application.version, Port = r.Port, Map = r.Map, Players = r.Players, Max = r.Max, Racing = r.Racing, Code = isPublic || m.Kind == "code" ? r.Code : "" });
                try { _host.Send(data, data.Length, from); } catch (SocketException) { }
            }
            while (Receive(_query, out var m, out var from))
            {
                if (m.Kind != "room" || m.Port is <= 0 or > 65535 || _wantCode != null && m.Code != _wantCode) continue;
                string name = m.Name ?? "";
                found(new RoomInfo
                {
                    Id = m.Id, Name = name.Length > 28 ? name[..28] : name, Code = m.Code, Address = from.Address.ToString(), Port = (ushort)m.Port, Map = MapCatalog.Wrap(m.Map),
                    Players = m.Players, Max = m.Max, Racing = m.Racing, Version = m.Version
                });
            }
        }

        /// Stops answering for a while when somebody is guessing codes.
        bool Allowed(string asked, string code)
        {
            if (Time.realtimeSinceStartup > _wrongReset) { _wrong = 0; _wrongReset = Time.realtimeSinceStartup + 20; }
            if (_wrong > 30) return false;
            if (asked == code) return true;
            _wrong++;
            return false;
        }

        static byte[] Pack(Message m) => Encoding.UTF8.GetBytes(JsonUtility.ToJson(m));

        static bool Receive(UdpClient c, out Message m, out IPEndPoint from)
        {
            m = null; from = null;
            try
            {
                while (c != null && c.Available > 0)
                {
                    from = new IPEndPoint(IPAddress.Any, 0);
                    var data = c.Receive(ref from);
                    if (data.Length > 1000) continue;
                    try { m = JsonUtility.FromJson<Message>(Encoding.UTF8.GetString(data)); } catch (ArgumentException) { continue; }
                    if (m != null && m.App == App) return true;
                }
            }
            catch (SocketException) { }
            return false;
        }

        /// Windows reports "port unreachable" as an error on the next receive; switch that off.
        static void Quiet(UdpClient c)
        {
            if (Application.platform is RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor or RuntimePlatform.WindowsServer)
                try { c.Client.IOControl(-1744830452, new byte[] { 0 }, null); } catch (Exception e) when (e is SocketException or NotSupportedException) { }
        }

        public void Dispose() { StopHosting(); _query?.Close(); _query = null; }
    }
}