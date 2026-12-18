using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

// Discovery is separate from gameplay traffic. This code runs only during connection setup.
public static class CoreCarryLanDiscovery
{
    internal const string QueryPrefix = "YDA_THREAD_DISCOVER_V1";
    internal const string ReplyPrefix = "YDA_THREAD_SERVER_V1";
    internal static readonly int[] DiscoveryPorts = { 48081, 48082 };

    public sealed class Announcement
    {
        public string Url, Instance, HostName;
    }
    internal sealed class Result
    {
        internal readonly List<Announcement> Servers = new List<Announcement>();
        internal readonly HashSet<string> LocalAddresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }
    public sealed class Group
    {
        public readonly HashSet<string> Urls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Instances = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal void Add(Announcement a)
        { Urls.Add(a.Url); Instances.Add(a.Instance); if (!string.IsNullOrEmpty(a.HostName)) Names.Add(a.HostName); }
        internal void Merge(Group other)
        { Urls.UnionWith(other.Urls); Instances.UnionWith(other.Instances); Names.UnionWith(other.Names); }
    }

    internal static bool IsLanAddress(IPAddress address)
    {
        if (address == null || address.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] b = address.GetAddressBytes();
        return b[0] == 10 || b[0] == 127 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
            (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    private static bool Hex32(string value)
    {
        if (value == null || value.Length != 32) return false;
        foreach (char c in value)
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) return false;
        return true;
    }

    public static bool TryParseReply(string reply, string nonce, IPEndPoint sender, out Announcement result)
    {
        result = null;
        if (sender == null || !IsLanAddress(sender.Address) || reply == null || reply.Length > 512) return false;
        if (sender.Port != DiscoveryPorts[0] && sender.Port != DiscoveryPorts[1]) return false;
        string[] parts = reply.Split(' ');
        int port;
        if ((parts.Length != 4 && parts.Length != 5) || parts[0] != ReplyPrefix || parts[1] != nonce ||
            !Hex32(nonce) || !Hex32(parts[3]) || !int.TryParse(parts[2], out port) || port < 1 || port > 65535) return false;
        string name = "";
        if (parts.Length == 5)
        {
            try { name = Uri.UnescapeDataString(parts[4]).TrimEnd('.'); }
            catch (UriFormatException) { return false; }
            if (name.Length > 253 || Uri.CheckHostName(name) != UriHostNameType.Dns) name = "";
        }
        result = new Announcement { Url = new UriBuilder("http", sender.Address.ToString(), port).Uri.GetLeftPart(UriPartial.Authority),
            Instance = parts[3], HostName = name };
        return true;
    }

    private static List<IPAddress> BroadcastTargets(Result result)
    {
        var targets = new List<IPAddress> { IPAddress.Loopback, IPAddress.Broadcast };
        result.LocalAddresses.Add(IPAddress.Loopback.ToString());
        try
        {
            foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (UnicastIPAddressInformation address in adapter.GetIPProperties().UnicastAddresses)
                {
                    if (!IsLanAddress(address.Address)) continue;
                    result.LocalAddresses.Add(address.Address.ToString());
                    IPAddress mask = address.IPv4Mask;
                    if (mask == null) continue;
                    byte[] a = address.Address.GetAddressBytes(), m = mask.GetAddressBytes();
                    if (m.Length != 4 || (m[0] | m[1] | m[2] | m[3]) == 0 ||
                        (m[0] & m[1] & m[2] & m[3]) == 255) continue;
                    var b = new byte[4];
                    for (int i = 0; i < 4; i++) b[i] = (byte)(a[i] | (m[i] ^ 255));
                    var target = new IPAddress(b);
                    if (!targets.Contains(target) && targets.Count < 16) targets.Add(target);
                }
            }
        }
        catch (NetworkInformationException) { }
        catch (PlatformNotSupportedException) { }
        catch (NotImplementedException) { }
        return targets;
    }

    internal static Result Discover(int milliseconds, CancellationToken token)
    {
        var result = new Result();
        List<IPAddress> targets = BroadcastTargets(result);
        string nonce = Guid.NewGuid().ToString("N");
        byte[] query = Encoding.ASCII.GetBytes(QueryPrefix + " " + nonce), buffer = new byte[512];
        using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Broadcast, true);
            socket.Bind(new IPEndPoint(IPAddress.Any, 0));
            socket.ReceiveTimeout = 100;
            var timer = Stopwatch.StartNew();
            long nextSend = 0;
            while (timer.ElapsedMilliseconds < milliseconds)
            {
                token.ThrowIfCancellationRequested();
                if (timer.ElapsedMilliseconds >= nextSend)
                {
                    nextSend = timer.ElapsedMilliseconds + 250;
                    foreach (IPAddress target in targets)
                        foreach (int port in DiscoveryPorts)
                            try { socket.SendTo(query, new IPEndPoint(target, port)); } catch (SocketException) { }
                }
                try
                {
                    if (!socket.Poll(20000, SelectMode.SelectRead)) continue;
                    EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
                    int count = socket.ReceiveFrom(buffer, ref sender);
                    Announcement found;
                    if (result.Servers.Count < 32 && TryParseReply(Encoding.ASCII.GetString(buffer, 0, count), nonce,
                        sender as IPEndPoint, out found)) result.Servers.Add(found);
                }
                catch (SocketException) { Thread.Sleep(10); }
            }
        }
        return result;
    }

    public static List<Group> GroupServers(List<Announcement> announcements)
    {
        var groups = new List<Group>();
        foreach (Announcement a in announcements)
        {
            Group target = null;
            for (int i = groups.Count - 1; i >= 0; i--)
            {
                Group g = groups[i];
                if (!g.Urls.Contains(a.Url) && !g.Instances.Contains(a.Instance)) continue;
                if (target == null) target = g;
                else { target.Merge(g); groups.RemoveAt(i); }
            }
            if (target == null) { target = new Group(); groups.Add(target); }
            target.Add(a);
        }
        return groups;
    }

    public static bool TryServerSetting(string setting, int defaultPort, out string baseUrl, out string host)
    {
        baseUrl = host = null;
        if (string.IsNullOrWhiteSpace(setting) || setting.Length > 1024 || defaultPort < 1 || defaultPort > 65535) return false;
        setting = setting.Trim();
        bool explicitScheme = setting.IndexOf("://", StringComparison.Ordinal) >= 0;
        if (setting.StartsWith("ws://", StringComparison.OrdinalIgnoreCase)) setting = "http://" + setting.Substring(5);
        if (setting.StartsWith("wss://", StringComparison.OrdinalIgnoreCase)) setting = "https://" + setting.Substring(6);
        Uri uri;
        if (!Uri.TryCreate(explicitScheme ? setting : "http://" + setting, UriKind.Absolute, out uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https") || string.IsNullOrEmpty(uri.Host) ||
            uri.Port < 1 || uri.Port > 65535 || !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || uri.AbsolutePath != "/") return false;
        var builder = new UriBuilder(uri);
        // Bare PC names and IPs use the game's HTTP port. Explicit URLs retain their ports.
        if (!explicitScheme && uri.IsDefaultPort && setting.IndexOf(':') < 0) builder.Port = defaultPort;
        baseUrl = builder.Uri.GetLeftPart(UriPartial.Authority);
        host = builder.Host.TrimEnd('.');
        return true;
    }
}
