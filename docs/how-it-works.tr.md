# LanBeam nasıl çalışır

[English](how-it-works.md) · [README'ye dön](../README.tr.md)

İki parçadan oluşur: `src/LanBeam.Core` (keşif, güvenlik, protokol, aktarım; arayüzü yok) ve `src/LanBeam.Avalonia` (Windows ve macOS için ortak arayüz).

## Cihazları bulma

Her cihaz 5 saniyede bir bütün ağ arayüzlerinden UDP multicast (`239.255.42.99:45654`) ve broadcast ile kendini duyurur, duyduklarına yanıt verir. 15 saniye ses gelmeyen yol düşer. Kablo takılınca ya da çekilince hemen yeni duyuru yapılır.

LanBeam her cihazı hangi arayüzden gördüğünü tutar. Bir bilgisayara aynı anda USB4, Ethernet ve Wi-Fi üzerinden ulaşılabilmesi bundandır.

## Yol seçimi

Sıralamada önce USB4 gelir, sonra hat hızına göre diğerleri, en sonda sanal bağdaştırıcılar (VPN). **Bağlantılar** sayfasında üç seçenek vardır:

| Seçenek | Ne yapar |
|---|---|
| Otomatik | En hızlı yolu kullanır. İkinci yol, hat hızı en hızlının en az onda biriyse katılır. |
| En hızlısı | Yalnız bir yol kullanır. |
| Hepsi birden | Dosyaları ayrı yolların hepsine paylaştırır. |

Bağlantılar seçilen arayüze sabitlenir, trafik başka arayüze kaymaz. Başka bir yol da kullanılırken biri koparsa yarım parçalar kalan yola geçer. Kullanılan tek yol koptuysa gönderen, ulaşabildiği sıradaki yoldan yeniden bağlanıp sürdürür. En az iki kat hızlı bir yol geri gelirse (yeniden takılan kablo) gönderen önce oradan bağlanabildiğini sınar, sonra aktarımı kaldığı yerden o yola taşır. Bitmesine 10 saniyeden az kalan aktarım yol değiştirmez.

Alıcı 0.4.x ise tek yol kullanılır.

## Veri aktarımı

- TCP 45655 üzerinden bir TLS kontrol bağlantısı ve paralel TLS veri bağlantıları (varsayılan 4, Ayarlar'dan 1-8).
- Dosyalar 16 MB'lik parçalara bölünür. Bütün bağlantılar aynı kuyruktan beslenir.
- Her parça xxHash3 özeti taşır. Alıcı, özeti tutmayan parçayı yeniden ister.
- Kabulden önce boş disk alanı denetlenir.

## Duraklatma ve devam

Alıcı, her gönderen ve içerik için biten parçaların kaydını tutar. Aynı içerik duraklatma ya da kopmadan sonra yeniden gelince sormadan aynı klasörde sürer. Gönderen aktarımı iptal ettiyse alıcıya yeniden sorulur. Yarım kalan dosya bu arada diskte değiştiyse parçaları atlanmadan önce yeniden doğrulanır.

Aktarımı alıcı iptal ettiyse yeniden gönderildiğinde önce sorulur.
