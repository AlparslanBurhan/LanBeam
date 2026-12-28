# Güvenlik

[English](security.md) · [README'ye dön](../README.tr.md)

LanBeam güvendiğiniz ev ve ofis ağları içindir. Kod kendi içinde incelendi; dışarıdan bir denetimden geçmedi.

## İki bilgisayar arasında

Bütün aktarımlar TLS 1.2 ya da 1.3 içinde, doğrudan bir bilgisayardan diğerine gider. Arada sunucu yoktur. Keşif duyuruları şifreli değildir: aynı ağdaki herkes cihazın adını, adresini ve sertifika parmak izini görebilir.

## Kimlik

Her cihaz ilk açılışta kendi ECDSA P-256 sertifikasını üretir. Kimliği bu sertifikanın SHA-256 parmak izidir ve Ayarlar'da görünür. Özel anahtar cihazda kalır: Windows'ta DPAPI ile korunur, macOS'ta yalnız sahibi okuyabilir (600 izni).

## Eşleştirme

İki cihaz ilk karşılaştığında alıcı altı haneli kodu gösterir, gönderen girer.

- Kod, parolayla doğrulanan bir anahtar değişimi olan **J-PAKE** ile denetlenir. Kod hiç gönderilmez; görüşmeyi kaydeden biri de kodları çevrimdışı deneyemez.
- Görüşme iki tarafın TLS sertifikasına bağlıdır. Araya giren biri kodu bilmeden eşleşemez.
- Her eşleştirmede üç deneme vardır. Art arda üç başarısız eşleştirmeden sonra bekleme, istek hangi adresten gelirse gelsin 6 saniyeden 5 dakikaya kadar uzar. Bu yüzden bilerek başarısız olan biri yeni eşleştirmeleri geciktirebilir; eşleşmiş cihazlar etkilenmez.

Sonrasında her cihaz diğerini yalnız aynı sertifikayla kabul eder. Tanıdık bir ad farklı kimlikle gelirse eşleştirme penceresi bunu söyler.

0.5.0'da eşleştirme yöntemi değişti. 0.4.x ile eşleşmiş cihazlar çalışmayı sürdürür; yeni eşleştirme için ikisinde de 0.5.0 gerekir.

## Dışarıdan gelene konan sınırlar

- Eşleşmeden önce ileti boyutu, bağlantı sayısı ve el sıkışma süresi sınırlıdır.
- Gelen adlar denetlenir; dosyalar seçilen klasörün dışına çıkamaz.
- Özel avatarlar yalnız eşleşmiş cihazlara verilir.
- Windows güvenlik duvarı kuralı «Özel» ve «Etki alanı» ağlarını kapsar. «Genel» ağlarda yalnız doğrudan kablonun adres aralığına (169.254.0.0/16) izin verir, çünkü Windows USB4 kablosunu «Genel» ağ sayar.

## Sorun bildirme

[Issue](https://github.com/AlparslanBurhan/LanBeam/issues) açın. Ayrıntıların herkese açık olmaması gerekiyorsa yalnız bunu yazın, ayrıntıyı eklemeyin.
