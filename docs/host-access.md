# Linux sunucu erişimi / Linux host access

## Türkçe

Standart Docker Compose kurulumunda kapalıdır. Bu paket aynı makinede çalışan Hub ve **local-host** içindir. Uzak ajanlar için [SSH](ssh.md) ve [dosya](files.md) ayarlarını hedefe göre yapın.

### Açma

**Sürüm** Bu paket 2.0 içindir. Önizleme sırasında yayımlanmış eski imaj yerine [yerel önizleme imajını](../README.tr.md) kullanın. İlk kayıt ve paket işlemlerinde aynı Compose dizinini kullanın.

Önce Hub'ı kurun, yönetici hesabını ve HTTPS erişimini doğrulayın. Yönetici oturumlarını ve mevcut [MCP izinlerini](mcp.md) gözden geçirin. Önceden verilmiş terminal, systemd ve dosya yetkileri bu paketin açılmasıyla kullanılabilir hale gelebilir. Güvendiğiniz sürümün dosyalarını kullanın.

Bu komutlar depodaki standart docker-compose.yml, aynı Compose projesi ve kök yetkili Docker içindir. Linux systemd, Python 3.10+, sudo, Docker Compose v2, çalışan OpenSSH sunucusu ve yerel Ed25519 sunucu anahtarı gerekir. Hub imajında SSH istemcisi olmalıdır. Ubuntu 24.04 üzerinde sınandı. Özel Compose dosyaları, uzak Docker, rootless Docker, SELinux ve SSH kullanıcı kısıtlamaları ayrıca değerlendirilmelidir.

Depo kökünde yönetici olarak etkinleştirin. Hub kısa süreliğine yeniden oluşturulur. Aynı veri volume'ünü kullandığınızı doğrulayın.

```sh
sudo bash deploy/host-access/setup.sh enable --apply
```

Özel bir kurulumda yalnız hazırlık için --apply seçeneğini çıkarın. Oluşan /etc/corvus-host/compose.yaml dosyasını inceleyin. Sonraki güncellemelerde de aynı ek dosyayı kullanın. Yalnız ana dosya ile yeniden oluşturmak bu bağlantıları kaldırır.

```sh
sudo docker compose -f docker-compose.yml -f /etc/corvus-host/compose.yaml up -d --wait corvus
```

### Kapsam ve kontrol

- Ek dosya yerel Hub için `CORVUS_SYSTEMD_ENABLED=true` ayarlar. Docker dışında aynı seçimi yalnız gereken Hub veya Agent sürecine verin. Bu değer tek başına Linux işletim sistemi izinlerini değiştirmez. İlk kurulumda kapalıdır.
- `--apply` aynı dizin, Compose proje adı ve veri birimi adıyla kullanılmalıdır. Kurulum SSH kimliğini, systemd listesini, günlük sorgusunu ve özel dizini de denetler. Hata durumunda hazır olduğu varsayılmaz.

- Sadece bu Hub'a ayrılan iç Docker ağı üzerinden mevcut SSH portuna bağlanılır. UFW etkinse yalnız köprüdeki sabit istemci IP'sinden köprü ağ geçidine SSH izni eklenir. Diğer güvenlik duvarları otomatik değişmez. SSH sunucusunun dinleme ayarları değişmez.
- corvus-ops ayrı, etkileşimli bir Linux hesabıdır. Bu hesaba sudo izni verilmez. Systemd ve günlük işlemleri farklı bir anahtar ve komutu sabitlenmiş corvus-units hesabıyla yürütülür. Bu hesap etkileşimli terminal açamaz. Profilde sunucu anahtarı sabitlenir. Özel anahtar yalnız Hub'a salt okunur bağlanır. Bu bir kabuk hesabıdır ve normal Linux kullanıcılarının okuyabildiği verilere erişebilir.
- Yöneticiye ait yardımcı, servis ve zamanlayıcı listesi, servis günlükleri, servis başlatma, durdurma, yeniden başlatma, etkinleştirme ve devre dışı bırakma ile zamanlayıcı başlatma ve durdurmayı destekler. Komutlar sabit biçimlerde denetlenir. Herhangi bir geçerli servis adı kullanılabilir. Kritik servisleri durdurmak bağlantıyı kaybettirebilir. Docker soketine erişim ayrıca çok yüksek yetki sağlayabilir.
- Dosya yöneticisi sadece /srv/corvus-files altında çalışır. Bu özel dizine uygulama sırlarını veya sunucunun kökünü bağlamayın. Mevcut yönetilmeyen bir dizinin üzerine yazılmaz.
- Ayarlar → MCP → Yeni bağlantı → Yerel Sunucu bölümünde profil, systemd ve dosya durumunu inceleyin. Profilin varlığı oturum açılabildiğini tek başına kanıtlamaz. Terminalde id -un sonucunu, Servisler bölümündeki systemd listesini ve Dosyalar sayfasını doğrulayın. MCP için ayrıca süreli, en dar kapsamlı izni verin. Paket MCP anahtarı üretmez ve tam yetkiyi kendiliğinden seçmez. SSH kimliği kurulum sırasında oluşturulur.

### Kapatma

Önce MCP anahtarlarını iptal edin, terminali ve hesaba ait açık işleri kapatın. Standart projede aşağıdaki komut ek bağlantıları kaldırarak Hub'ı yeniden oluşturur. Başka bir dağıtımda önce kendi yapılandırmanızla ek bağlantılar olmadan Hub'ı yeniden oluşturun ve ardından --apply olmadan disable çalıştırın.

```sh
sudo bash deploy/host-access/setup.sh disable --apply
```

İki hesap, iki özel anahtar, yardımcı, sudo kuralı, iç ağ ve eklenen UFW kuralı kaldırılır. Yönetilen dosyalar ve Hub verileri korunur. Hazırlık başarılı olup Compose başarısız olursa yeniden enable çalıştırmak yerine ek dosyayla Compose adımını tekrar deneyin veya kapatma adımlarını uygulayın.

## English

Off by default. Use a 2.0 build and keep the same Compose project directory and volume. The overlay opts into systemd with `CORVUS_SYSTEMD_ENABLED=true`. Native Hub or Agent processes need explicit opt-in on each target. This option is for the local Linux Hub only. Review active administrator sessions and existing [MCP grants](mcp.md) before enabling it. Previously granted tools may become usable. Use a trusted checkout with the stock Compose project, the same data volume, rootful Docker, Compose v2, systemd, Python 3.10+, sudo and OpenSSH with an Ed25519 host key. The commands above recreate the Hub. Run enable --apply from the repository root. Keep using both Compose files on upgrades. For custom deployments omit --apply, review the generated overlay and apply it to your own deployment.

The installer creates a dedicated internal network and two source-restricted SSH identities. The interactive corvus-ops account has no sudo grant. The corvus-units identity can only invoke the root-owned systemd helper through a forced command. Active UFW gets one rule for that client and bridge gateway on the existing SSH port. Other firewalls are unchanged. The helper permits service lifecycle operations, timers and service logs. These can affect critical infrastructure. A shell can read world-readable files. Docker socket access can confer host-level control. The file manager uses only /srv/corvus-files. No MCP token is created.

Verify the local target under Settings → MCP, test id -un in the terminal, list systemd services and open Files. Revoke grants and end sessions before disable --apply. Custom deployments must detach the overlay first, then run disable without --apply. The managed files and Hub data are retained.
