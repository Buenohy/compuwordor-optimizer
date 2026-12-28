using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>O que a tomada RJ45 conta agora: link, velocidade negociada, DHCP e o gateway.</summary>
    internal sealed class LanState
    {
        public bool Present;
        public bool Up;
        public string Name = "";
        /// <summary>Negociada no link. Gigabit caindo para 100 denuncia par rompido no cabo/conector.</summary>
        public long SpeedMbps;
        public bool Dhcp;
        public string Gateway = "";
        public long? PingMs;
    }

    /// <summary>
    /// O teste do cabo de rede da seção 12.4, só com código gerenciado: serve ao desktop e ao item
    /// "Saída de cabo de rede" do checklist do notebook.
    /// </summary>
    internal static class LanLink
    {
        public static LanState Read(bool ping = true)
        {
            var s = new LanState();
            try
            {
                var wired = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
                        && !n.Description.Has("virtual") && !n.Description.Has("vpn") && !n.Description.Has("loopback"))
                    .OrderByDescending(n => n.OperationalStatus == OperationalStatus.Up)
                    .FirstOrDefault();
                if (wired == null) return s;
                s.Present = true;
                s.Name = wired.Description;
                s.Up = wired.OperationalStatus == OperationalStatus.Up;
                if (s.Up) s.SpeedMbps = wired.Speed / 1_000_000;
                var ip = wired.GetIPProperties();
                try { s.Dhcp = ip.GetIPv4Properties()?.IsDhcpEnabled ?? false; }
                catch (NetworkInformationException ex) { Log.Warn("RJ45, DHCP: " + ex.Message); }
                s.Gateway = ip.GatewayAddresses
                    .Select(g => g.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString() ?? "";
                if (ping && s.Up && s.Gateway.Length > 0) s.PingMs = PingOnce(s.Gateway);
            }
            catch (NetworkInformationException ex) { Log.Warn("RJ45: " + ex.Message); }
            return s;
        }

        private static long? PingOnce(string host)
        {
            try
            {
                using var p = new Ping();
                var r = p.Send(host, 1000);
                return r?.Status == IPStatus.Success ? r.RoundtripTime : null;
            }
            catch (PingException ex)
            {
                Log.Warn("RJ45, ping no gateway: " + ex.GetBaseException().Message);
                return null;
            }
        }

        /// <summary>A frase da aba e do resumo: "1 Gb/s, DHCP, gateway 10.0.0.1 em 1 ms".</summary>
        public static string Line(LanState s)
        {
            if (!s.Present) return "sem placa de rede com fio";
            if (!s.Up) return "sem link (cabo fora, ou porta/cabo ruim)";
            var speed = s.SpeedMbps >= 1000 ? (s.SpeedMbps / 1000d).ToString("0.#", Fmt.Culture) + " Gb/s" : s.SpeedMbps + " Mb/s";
            var parts = new System.Collections.Generic.List<string> { speed };
            if (s.Dhcp) parts.Add("DHCP");
            if (s.Gateway.Length > 0)
                parts.Add("gateway " + s.Gateway + (s.PingMs is { } ms ? $" em {ms} ms" : " sem resposta"));
            return string.Join(", ", parts);
        }
    }
}
