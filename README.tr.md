<p align="center"><picture>
<source media="(max-width: 600px) and (prefers-color-scheme: light)" srcset="docs/assets/hero-phone-day.svg">
<source media="(max-width: 600px)" srcset="docs/assets/hero-phone-dusk.svg">
<source media="(prefers-color-scheme: light)" srcset="docs/assets/hero-day.svg">
<img src="docs/assets/hero-dusk.svg" width="100%" alt="LanBeam. Suyun iki yakasında karşılıklı duran, aralarında ışık hattı olan iki deniz feneri.">
</picture></p>

<p align="center"><b>Dosyaları bir bilgisayardan diğerine doğrudan gönderin: elinizdeki ağdan ya da ikisinin arasına takılan USB4 kablosundan. Windows ve macOS.</b></p>

<p align="center"><a href="https://github.com/AlparslanBurhan/LanBeam/releases/latest">İndir</a> &nbsp;·&nbsp; <a href="#kurulum">Kurulum</a> &nbsp;·&nbsp; <a href="#bağlanmıyor-mu">Bağlanmıyor mu?</a> &nbsp;·&nbsp; <a href="README.md">English</a></p>

<p align="center"><a href="docs/assets/demo-tr.webp"><picture>
<source media="(prefers-reduced-motion: reduce)" srcset="docs/assets/demo-still-tr.webp">
<source media="(max-width: 600px)" srcset="docs/assets/demo-phone-tr.webp">
<img src="docs/assets/demo-tr.webp" width="100%" alt="LanBeam cihaz arıyor, USB4 kablosunun ucunda bir bilgisayar buluyor ve göndermeye başlıyor. Kablo çekiliyor, aktarım Ethernet üzerinden bitiyor.">
</picture></a></p>

<p align="center"><sub>Uygulamanın demo modu: arama, bulundu, gönderim, kablo çekildi, Ethernet üzerinden bitti. Adlar ve hızlar örnek veridir, ölçüm değildir.</sub></p>

LanBeam'i iki bilgisayarda da açın, birbirlerini bulurlar. Dosya ya da klasörü bırakın, karşı tarafta kabul edin, doğrudan oraya gider. Hesap, bulut ya da aradan geçen bir sunucu yoktur.

## Yolu kendisi seçer

<img src="docs/assets/link-usb4.svg" width="132" align="absmiddle" alt="">&nbsp;&nbsp; İki bilgisayarın arasında **USB4 ya da Thunderbolt kablosu**. Takılıysa önce o kullanılır.

<img src="docs/assets/link-ethernet.svg" width="132" align="absmiddle" alt="">&nbsp;&nbsp; **Ethernet**, modem ya da switch üzerinden.

<img src="docs/assets/link-wifi.svg" width="132" align="absmiddle" alt="">&nbsp;&nbsp; **Wi-Fi**, ikisi de aynı ağdaysa.

<img src="docs/assets/link-lost.svg" width="132" align="absmiddle" alt="">&nbsp;&nbsp; **Yollardan biri koparsa** aktarım kalan yoldan, kaldığı yerden sürer.

LanBeam en hızlı yolu kullanır, belirgin hız katacaksa ikinci yolu da ekler. İsterseniz yalnız en hızlı yolu ya da hepsini birden seçebilirsiniz. Birden çok yolun birlikte kullanılması için iki bilgisayarda da 0.5.0 gerekir. Kopan yol kullanılan tek yolsa yeniden bağlanmak birkaç saniye sürer.

**Gerçek kabloyla denendi:** 101 GB'lık bir oyun klasörü, Apple silicon bir Mac'ten Windows 11 bilgisayara 20 Gb/s USB4 bağlantıyla 5 dakika 26 saniyede geçti; ortalama yaklaşık 310 MB/sn. Hızı alıcının SSD'si belirledi; kablo kısa sürelerle 2 GB/sn dolayına çıktı.

## Bütün bilgisayarlar göz önünde

Seçili bilgisayar karşı kıyıda durur; yakındaki diğerleri tepelerde küçük fenerlerdir. İlk gönderimde altı haneli kod sorulur, sonrasında iki bilgisayar birbirini tanır. Alan taraf kimin, neyi, ne kadar gönderdiğini görür ve nereye kaydedileceğini seçer.

<p align="center"><picture><source media="(prefers-color-scheme: light)" srcset="docs/assets/nearby-day-tr.webp"><img src="docs/assets/nearby-dusk-tr.webp" width="408" alt="Seçili bilgisayar Stüdyo; arkasındaki tepelerde küçük fenerler olarak Dizüstü ve Salon"></picture>
<picture><source media="(prefers-color-scheme: light)" srcset="docs/assets/list-day-tr.webp"><img src="docs/assets/list-dusk-tr.webp" width="408" alt="Cihaz listesi: yakındaki bilgisayarlar, bağlantıları ve eşleşme durumları; altta eşleşmiş ama görünmeyen bir bilgisayar"></picture>
<picture><source media="(prefers-color-scheme: light)" srcset="docs/assets/code-day-tr.webp"><img src="docs/assets/code-dusk-tr.webp" width="408" alt="Altı haneli kodu gösteren eşleştirme penceresi"></picture>
<picture><source media="(prefers-color-scheme: light)" srcset="docs/assets/offer-day-tr.webp"><img src="docs/assets/offer-dusk-tr.webp" width="408" alt="Gelen aktarım: gönderen, ad, boyut, dosya sayısı ve kayıt klasörü; Reddet ve Kabul et düğmeleri"></picture></p>

- **Duraklatma ve devam.** Kopan bağlantı kendiliğinden yeniden kurulur, aynı klasörde sürer.
- **Varışta denetim.** Her parça doğrulanır, bozuk çıkan yeniden gönderilir.
- **Üzerine yazmaz.** Aynı ad varsa yeni kopya "ad (2)" olur.
- **Uyutmaz.** Aktarım sürerken bilgisayar boşta uykuya geçmez; pencere kapalıyken de tray'den ya da menü çubuğundan dosya alır.
- **Şifreli.** İki bilgisayar arasındaki trafik TLS ile korunur. [Güvenlik nasıl çalışır](docs/security.tr.md)

## Kurulum

**Windows 10 / 11 (x64).** [Releases](https://github.com/AlparslanBurhan/LanBeam/releases/latest) sayfasından `LanBeam.App.exe` dosyasını indirip çalıştırın. Kurulum programı yoktur, .NET kurmanız da gerekmez. Sorulduğunda güvenlik duvarı kuralına izin verin; yoksa bilgisayar gönderir ama alamayabilir. Uygulamayı kalıcı yapmak için **Ayarlar → Sabit konuma kur ve masaüstü kısayolu oluştur** deyin; sağ tık menüsü de aynı sayfadadır.

**macOS 12 ve üstü.** [Releases](https://github.com/AlparslanBurhan/LanBeam/releases/latest) sayfasından `LanBeam-apple-silicon.dmg` (M serisi) ya da `LanBeam-intel.dmg` dosyasını indirip LanBeam'i Applications klasörüne sürükleyin. Uygulama Apple onaylı (notarized) olmadığı için ilk açılış engellenir. Bir kez açmayı deneyin, sonra **Sistem Ayarları → Gizlilik ve Güvenlik** altında **Yine de Aç** deyip onaylayın. macOS sorduğunda yerel ağ erişimine izin verin. LanBeam'in kullandığı .NET 10'u Microsoft yalnız macOS 15 ve üstünde destekler.

**Sonra:** LanBeam'i iki bilgisayarda da açın, dosyaları pencereye bırakın, diğer ekranda görünen kodu girin. Kod bir kez sorulur.

**0.4.x'ten mi geçiyorsunuz?** Eşleşmiş bilgisayarlar birbiriyle çalışmayı sürdürür. Yeni eşleştirme için ikisinde de 0.5.0 gerekir.

## Bağlanmıyor mu?

**Bağlantılar → Sorun gider** bilgisayarı denetler, neyin yanlış olduğunu söyler ve yapabildiği yerde düzeltmeyi sunar.

- **USB 3 kablosu.** Düz USB 3 kablosu iki bilgisayarı birbirine bağlamaz, çünkü ikisi de yöneten uç olmak ister. İki bilgisayarda da USB4 ya da Thunderbolt girişi ve buna uygun kablo gerekir. Yoksa aynı ağı ya da USB-Ethernet adaptörünü kullanın.
- **Kablo Mac kilitliyken takıldı.** macOS kabloyu kapalı tutar, kilidi sonradan açmak yetmez. Mac'in kilidini açın, kabloyu çıkarıp yeniden takın, sorarsa izin verin.
- **Windows gönderiyor ama alamıyor.** Güvenlik duvarı kuralı eksiktir ya da Windows ağı «Genel» sayıyordur. Sorun gider ikisini de düzeltebilir. Kuralı 0.5.1'den önce eklediyseniz USB4 kablosunu da kapsaması için bir kez yenileyin: **Ayarlar → Güvenlik duvarı kuralını onar**.
- **Kablo Mac'e yaklaşık 18 saniyede bağlanıyor.** macOS önce bir adres verilmesini bekler. Mac'teki Sorun gider sabit bir adres ayarlayabilir.
- **Mac kimseyi görmüyor.** **Gizlilik ve Güvenlik → Yerel Ağ** listesinde LanBeam'e izin verin.
- **Aynı Wi-Fi, yine de görünmüyor.** Misafir ağları cihazları çoğu zaman birbirinden ayırır; VPN de aynısını yapabilir.

<p align="center"><picture><source media="(prefers-color-scheme: light)" srcset="docs/assets/check-day-tr.webp"><img src="docs/assets/check-dusk-tr.webp" width="680" alt="Sorun gider sonucu: Windows Ethernet ağını Genel sayıyor, yanında Ağı Özel yap düğmesi; kablo bağlı ama LanBeam karşıda görünmüyor"></picture></p>

## Daha fazlası

- [Nasıl çalışır](docs/how-it-works.tr.md): keşif, yollar, parçalar, devam etme
- [Güvenlik](docs/security.tr.md): kimlik, eşleştirme, sınırlar
- [macOS'ta derleme](src/LanBeam.Avalonia/macos/README-macos.md) (İngilizce)

<details><summary>Kaynaktan derleme</summary>

.NET 10 SDK gerekir.

```bash
dotnet run --project src/LanBeam.Avalonia              # çalıştır
dotnet run --project src/LanBeam.Avalonia -- --demo    # örnek cihazlar, ağ yok
dotnet publish src/LanBeam.Avalonia -p:PublishProfile=win-x64   # publish/LanBeam.App.exe
```

Motor `src/LanBeam.Core`, iki sistemin ortak arayüzü `src/LanBeam.Avalonia` içindedir.

</details>

## Lisans

[MIT](LICENSE). Üçüncü taraf bileşenler ve lisansları: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
