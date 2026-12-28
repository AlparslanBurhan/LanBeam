namespace LanBeam.Ui.Localization;

/// <summary>
/// DiagnosticCodes metinleri. Gövdede "1. " ile başlayan satırlar arayüzde numaralı adım olarak çizilir.
/// {0}, {1}: DiagnosticItem.Args (arayüz adı, hız, port).
/// </summary>
public static partial class Loc
{
    private static readonly Dictionary<string, (string Tr, string En)> DiagnosticStrings = new()
    {
        ["Str_Diag_Usb4Ready_Title"] = ("USB4 bağlantısı hazır", "USB4 connection is ready"),
        ["Str_Diag_Usb4Ready_Body"] = (
            "{0} arayüzü {1} hızında bağlı. Dosyalar kablodan gider.",
            "{0} is connected at {1}. Files travel over the cable."),

        ["Str_Diag_Usb4NoPeer_Title"] = ("USB4 kablosunun ucunda bilgisayar görünmüyor", "No computer seen at the other end of the USB4 cable"),
        ["Str_Diag_Usb4NoPeer_Body"] = (
            "Bu bilgisayarda USB4 var ama karşı uçtan yanıt gelmiyor. Kabloyla bağlanmak istiyorsanız:\n1. Kabloyu iki bilgisayarda da USB4 ya da Thunderbolt girişine takın. Yanında şimşek ya da 40 / 20 yazan giriş doğru olandır.\n2. Yalnız şarj için olan kablo iş görmez, düz USB 3 kablosu da yetmeyebilir; USB4 ya da Thunderbolt kablosu kullanın.\n3. Karşıda Mac varsa kilidini açın, sonra kabloyu çıkarıp yeniden takın. macOS, ekran kilitliyken takılan kabloyu kapalı tutar.",
            "This computer has USB4, but the other end is not responding. If you want to connect by cable:\n1. Plug the cable into a USB4 or Thunderbolt port on both computers. Look for a lightning bolt or the number 40 or 20 next to the port.\n2. A charge-only cable will not work and a plain USB 3 cable may not be enough; use a USB4 or Thunderbolt cable.\n3. If the other computer is a Mac, unlock it, then unplug the cable and plug it back in. macOS keeps a cable off if it was connected while the screen was locked."),

        ["Str_Diag_Usb4Unauthorized_Title"] = ("macOS, USB4 kablosunu kapalı tutuyor", "macOS is keeping the USB4 cable off"),
        ["Str_Diag_Usb4Unauthorized_Body"] = (
            "Kablo, Mac kilitliyken takıldığı için aksesuar güvenliği bağlantıyı açmadı. Kilidi sonradan açmak tek başına yetmez.\n1. Mac'in kilidini açın.\n2. Kabloyu çıkarın ve kilit açıkken yeniden takın.\n3. Mac aksesuara izin isterse «İzin Ver» deyin.",
            "The cable was plugged in while the Mac was locked, so accessory security did not enable it. Unlocking afterwards is not enough on its own.\n1. Unlock the Mac.\n2. Unplug the cable and plug it back in while the Mac is unlocked.\n3. If the Mac asks about the accessory, choose Allow."),

        ["Str_Diag_Usb4LinkNoDevice_Title"] = ("Kablo bağlı, LanBeam karşıda görünmüyor", "The cable is connected, but LanBeam is not seen on the other side"),
        ["Str_Diag_Usb4LinkNoDevice_Body"] = (
            "{0} arayüzü açık ama bu yolda bir LanBeam cihazı yanıt vermiyor.\n1. Diğer bilgisayarda LanBeam'in açık olduğuna bakın.\n2. Diğer bilgisayar Windows ise güvenlik duvarı kuralını oradaki LanBeam'den yenileyin.\n3. Diğer bilgisayar Mac ise Gizlilik ve Güvenlik altındaki Yerel Ağ listesinde LanBeam'e izin verin.",
            "{0} is up, but no LanBeam device responds on this path.\n1. Check that LanBeam is open on the other computer.\n2. If the other computer runs Windows, renew the firewall rule from LanBeam there.\n3. If the other computer is a Mac, allow LanBeam under Local Network in Privacy & Security."),

        ["Str_Diag_Usb4Blocked_Title"] = ("Güvenlik duvarı USB4 kablosunu engelliyor", "The firewall is blocking the USB4 cable"),
        ["Str_Diag_Usb4Blocked_Body"] = (
            "Windows, {0} kablo ağını her takılışta «Genel» sayar ve gelen bağlantıları kapatır. Bu bilgisayar kablodan dosya alamaz ve karşıdaki cihazı kabloda göremez.\n1. Aşağıdaki düğmeyle güvenlik duvarı kuralını yenileyin. Kural «Genel» ağlarda yalnız doğrudan kabloya izin verir.\n2. Windows'un yönetici onayını kabul edin.",
            "Windows treats the {0} cable network as Public each time it is plugged in and blocks incoming connections. This computer cannot receive files over the cable or see the other device on it.\n1. Renew the firewall rule with the button below. On Public networks the rule allows only a direct cable.\n2. Accept the Windows administrator prompt."),

        ["Str_Diag_Usb4NotSupported_Title"] = ("Bu bilgisayarda USB4 bulunamadı", "No USB4 found on this computer"),
        ["Str_Diag_Usb4NotSupported_Body"] = (
            "Kabloyla doğrudan bağlantı için iki bilgisayarda da USB4 ya da Thunderbolt girişi gerekir. Düz USB 3 kablosu iki bilgisayarı birbirine bağlamaz, çünkü ikisi de aynı kablonun yöneten ucu olmak ister. Diğer yollar:\n1. İki bilgisayarı aynı Wi-Fi ağına ya da aynı modeme bağlayın.\n2. USB 3 girişini kullanmak için USB-Ethernet adaptörü ve ağ kablosu takın.\n3. Ya da bilgisayardan bilgisayara aktarım için yapılmış USB köprü kablosu kullanın.",
            "A direct cable connection needs a USB4 or Thunderbolt port on both computers. A plain USB 3 cable cannot link two computers, because each one expects to be the host. Other ways to connect:\n1. Put both computers on the same Wi-Fi network or router.\n2. To use a USB 3 port, plug in a USB-Ethernet adapter and a network cable.\n3. Or use a USB bridge cable made for computer-to-computer transfer."),

        ["Str_Diag_Usb4SlowLink_Title"] = ("USB4 bağlantısı {1} hızında kuruldu", "USB4 connected at {1}"),
        ["Str_Diag_Usb4SlowLink_Body"] = (
            "{0} arayüzü 40 Gb/s yerine {1} bildiriyor. Aktarım bu hızda da çalışır. Daha yüksek hız için:\n1. Üstünde 40 ya da şimşek işareti olan bir kablo deneyin.\n2. Kabloyu arada hub ya da ekran olmadan doğrudan takın.",
            "{0} reports {1} instead of 40 Gb/s. Transfers work at this speed too. For a higher speed:\n1. Try a cable marked 40 or with a lightning bolt.\n2. Connect the cable directly, without a hub or display in between."),

        ["Str_Diag_Usb4SlowStart_Title"] = ("Kablo takılınca bağlantı geç kuruluyor", "The cable takes a while to connect"),
        ["Str_Diag_Usb4SlowStart_Body"] = (
            "macOS, {0} için önce bir adres verilmesini bekler. İki bilgisayar arasındaki kabloda adres veren yoktur, bu yüzden her takılışta yaklaşık 18 saniye geçer.\n1. Beklememek için aşağıdaki düğmeyle adresi sabitleyin.\n2. Bu kabloyla İnternet Paylaşımı kullanıyorsanız sabitlemeyin. Geri almak için Ağ ayarlarında {0} için TCP/IP bölümünde «DHCP Kullanarak» seçeneğine dönün.",
            "macOS first waits for {0} to be given an address. On a cable between two computers nothing hands one out, so about 18 seconds pass each time you plug it in.\n1. To skip the wait, set a fixed address with the button below.\n2. Do not do this if you use Internet Sharing over this cable. To undo it, open Network settings, choose {0}, and set TCP/IP back to Using DHCP."),

        ["Str_Diag_LinkLocalConflict_Title"] = ("{0} aynı adres aralığını kullanıyor", "{0} uses the same address range"),
        ["Str_Diag_LinkLocalConflict_Body"] = (
            "USB4 kablosunun kullandığı 169.254 ile başlayan adresler {0} arayüzünde de var. LanBeam kablonun arayüzünü doğrudan seçtiği için bir şey yapmanız gerekmez. Başka programlar kablo yolunu bulamazsa {0} bağlantısını geçici olarak kapatın.",
            "The 169.254 addresses used by the USB4 cable also exist on {0}. LanBeam selects the cable's interface directly, so you don't need to do anything. If other programs cannot find the cable path, turn {0} off temporarily."),

        ["Str_Diag_NetworkPublic_Title"] = ("Windows {0} ağını «Genel» sayıyor", "Windows treats {0} as a Public network"),
        ["Str_Diag_NetworkPublic_Body"] = (
            "LanBeam'in güvenlik duvarı kuralı yalnız «Özel» ağlarda geçerlidir. Ağ «Genel» kaldıkça bu yoldan dosya alınamayabilir ve diğer cihazlar bu bilgisayarı göremeyebilir.\n1. Bu ağdaki cihazlara güveniyorsanız ağı «Özel» yapın. Yönetici onayı istenir.\n2. Kafe ya da otel gibi ortak bir ağdaysanız «Genel» bırakın.",
            "LanBeam's firewall rule applies only on Private networks. While this network is Public, receiving files on this path may fail and other devices may not see this computer.\n1. If you trust the devices on this network, set it to Private. Administrator approval is required.\n2. On a shared network such as a café or hotel, leave it Public."),

        ["Str_Diag_FirewallMissing_Title"] = ("Güvenlik duvarı izni eksik", "Firewall permission is missing"),
        ["Str_Diag_FirewallMissing_Body"] = (
            "Windows Güvenlik Duvarı'nda LanBeam için kural yok. Bu bilgisayar dosya gönderebilir ama gelen dosyalar engellenebilir.\n1. Aşağıdaki düğmeyle kuralı ekleyin.\n2. Windows'un yönetici onayını kabul edin.",
            "Windows Firewall has no rule for LanBeam. This computer can send files, but incoming files may be blocked.\n1. Add the rule with the button below.\n2. Accept the Windows administrator prompt."),

        ["Str_Diag_PortBusy_Title"] = ("{0} numaralı port kullanılıyor", "Port {0} is in use"),
        ["Str_Diag_PortBusy_Body"] = (
            "LanBeam bu portu açamadığı için dosya alamaz.\n1. LanBeam'in başka bir kopyası açıksa kapatın.\n2. Sorun sürerse Ayarlar'dan başka bir port seçip LanBeam'i yeniden başlatın. Diğer cihazda da aynı portu yazın.",
            "LanBeam could not open this port, so it cannot receive files.\n1. Close any other copy of LanBeam that is running.\n2. If that does not help, choose another port in Settings and restart LanBeam. Set the same port on the other device."),

        ["Str_Diag_NoNetwork_Title"] = ("Ağ bağlantısı yok", "No network connection"),
        ["Str_Diag_NoNetwork_Body"] = (
            "Bu bilgisayarda çalışan bir ağ arayüzü görünmüyor. Şunlardan biri yeter:\n1. Wi-Fi'ı açıp diğer bilgisayarla aynı ağa bağlanın.\n2. İki bilgisayarı aynı modeme ağ kablosuyla bağlayın.\n3. İki bilgisayarda da USB4 ya da Thunderbolt varsa aralarına USB4 kablosu takın.",
            "No working network interface was found on this computer. Any one of these is enough:\n1. Turn on Wi-Fi and join the same network as the other computer.\n2. Connect both computers to the same router with network cables.\n3. If both have USB4 or Thunderbolt, connect them with a USB4 cable."),

        ["Str_Diag_NoDevices_Title"] = ("Ağ çalışıyor, başka LanBeam cihazı görünmüyor", "The network works, but no other LanBeam device is seen"),
        ["Str_Diag_NoDevices_Body"] = (
            "1. Diğer bilgisayarda LanBeam'in açık olduğuna bakın.\n2. İki bilgisayarın aynı ağda olduğunu doğrulayın. Misafir Wi-Fi ağları cihazların birbirini görmesini engelleyebilir.\n3. VPN açıksa iki tarafta da kapatıp deneyin.\n4. Diğer bilgisayar Mac ise Gizlilik ve Güvenlik altındaki Yerel Ağ listesinde LanBeam'e izin verin.",
            "1. Check that LanBeam is open on the other computer.\n2. Make sure both computers are on the same network. Guest Wi-Fi networks can stop devices from seeing each other.\n3. If a VPN is on, turn it off on both sides and try again.\n4. If the other computer is a Mac, allow LanBeam under Local Network in Privacy & Security."),

        ["Str_Diag_LinkReady_Title"] = ("{0} çalışıyor", "{0} is working"),
        ["Str_Diag_LinkReady_Body"] = (
            "Bağlantı hızı {1}. Dosyalar bu yoldan aktarılabilir.",
            "Link speed is {1}. Files can travel over this path."),
    };
}
