using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace LanBeam.Core.Network;

/// <summary>Soketi belirli bir yerel arayüze sabitler.</summary>
internal static class PathSocket
{
    /// <summary>XNU bsd/netinet/in.h: IP_BOUND_IF.</summary>
    private const int MacIpBoundIf = 25;

    /// <summary>
    /// 169.254/16 gibi birden çok arayüzde bulunan aralıkta rota tablosu yanlış arayüzü seçebilir.
    /// Windows kaynak adrese bakarak doğru arayüzden gönderir; macOS'ta kaynak adres yetmez,
    /// arayüzün kendisi seçilir.
    /// </summary>
    public static void Bind(Socket socket, LocalLink link, int port = 0)
    {
        if (OperatingSystem.IsMacOS() && if_nametoindex(link.InterfaceId) is var index and > 0)
            socket.SetRawSocketOption(0 /* IPPROTO_IP */, MacIpBoundIf, BitConverter.GetBytes(index));
        socket.Bind(new IPEndPoint(IPAddress.Parse(link.Address), port));
    }

    [DllImport("libc")]
    private static extern uint if_nametoindex([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
}
