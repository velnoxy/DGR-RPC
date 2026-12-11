# DGR RPC

**Drunken Goddess Reflux** (Steam: *PUKEY GODDESS SHOT TRICK*) için Discord Rich Presence.
Oyun kendi başına Discord'a bir şey göndermiyor; bu proje oyundan canlı veri okuyup profilinde gösteriyor.

> Resmî bir proje değildir; oyunun yapımcısı/yayıncısıyla bağlantısı yoktur.

## Ne gösterir

| Ekran | Örnek |
|---|---|
| Ana menü | `Ana menüde` · `Pandemonium'a girmeye hazırlanıyor` |
| Gezinme | `LEVEL 3 · Pandemonium'da geziniyor` · `Round 11` |
| Femme maçı | `LEVEL 3 · Femme ile içiyor` · `Ben 12/36 · Femme 40/117` |
| Duraklatma | `LEVEL 3 · Oyunu duraklattı` |

Zamanlayıcı oyunun açıldığı andan itibaren işler ve ekran değişince sıfırlanmaz. Tüm metinler TR/EN olarak ayarlanabilir.

## Kurulum

1. [Releases](../../releases) sayfasından `DGR-RPC-Setup.exe` dosyasını indir ve çalıştır.
2. Kurulum Steam klasörünü kendisi bulur (bulamazsa sen seç).
3. Oyunu aç. Uygulama oyunla birlikte tepsiye gelir, oyun kapanınca kendiliğinden kapanır.

Ayarlar için Başlat menüsünden **DGR RPC**'yi aç: aç/kapa anahtarı, dil, şablonlar, güncelleme aralığı, kendi resmini yükleme.

> Windows imzasız kurulum dosyaları için SmartScreen uyarısı verebilir.

## Nasıl çalışır

```
oyun (Unreal Engine 5)
  └─ UE4SS + Lua modu ──► state.json   (yalnızca okur)
                              │
              DGR RPC (tepsi uygulaması) ──► Discord (yerel IPC)
```

- **Lua modu** ([`PukeyRpc-ue4ss`](PukeyRpc-ue4ss)) oyun nesnelerini **salt okunur** okur (level, round, sarhoşluk, ekran, duraklatma). Oyun değerlerini değiştirmez.
- **Uygulama** ([`PukeyRpcSettings`](PukeyRpcSettings), C# / WPF) `state.json` dosyasını okur, Discord'un yerel IPC borusuyla durumu gönderir. **Hesap token'ı veya şifre kullanılmaz.**
- Discord kapalıysa ya da sonradan açılırsa kendisi yeniden bağlanır. Güncellemeler değişiklik olduğunda gönderilir.

## Kaynaktan derleme

Gereksinimler: .NET 8 SDK, [Inno Setup 6](https://jrsoftware.org/isinfo.php), UE4SS v4.0.0 zip dosyası.

```powershell
gh release download v4.0.0 -R UE4SS-RE/RE-UE4SS -p UE4SS_v4.0.0.zip -D $env:TEMP\ue4ss_dl
powershell -File installer\build-payload.ps1
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\PukeyRpc.iss
```

Çıktı: `dist\DGR RPC Setup.exe` (release dosyası `DGR-RPC-Setup.exe` adıyla yüklenir). Uygulamanın `app.ico` dosyası gerekir; kendi ikonunla değiştirebilirsin.

## Yapılandırma

`...\Binaries\Win64\ue4ss\Mods\PukeyRpc\config.json` (uygulama canlı okur, yeniden başlatma gerekmez):
`applicationId`, `language`, `updateSeconds` (en az 5), `timestampMode` (`session` | `match`), `templates`, `userImageUrl`.
Şablon değişkenleri: `{level} {round} {turn} {wins} {cards} {handLimit} {myIntox} {myMax} {femIntox} {femMax} {cups}`.

## Bilinen sınırlar

- Oyun güncellenirse sınıf/alan adları değişebilir; bulunamayan alan atlanır, kalanlar çalışmaya devam eder.
- Kendi resmini yüklemek resmi `catbox.moe` sitesine gönderir; bağlantıyı bilen herkes görebilir.
- Discord güncellemeleri sınırlar; 5 saniyenin altı desteklenmez.

## Teşekkür

[UE4SS](https://github.com/UE4SS-RE/RE-UE4SS) (MIT lisansı) kurulum paketine dahildir.
