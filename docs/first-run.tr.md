# Corvus 2.0 ilk kurulumu

[Compose dosyasını](../docker-compose.yml) kaydet ve bulunduğu dizinde `docker compose up -d --wait` çalıştır. Sürümü sabitlemek için `ghcr.io/brhnshn/corvus:2.0.0` kullan.

[Paneli aç](http://127.0.0.1:8090). Uzak sunucuda bağlantı için kendi bilgisayarında `ssh -N -L 8090:127.0.0.1:8090 kullanici@sunucu` çalıştır. Paylaşılan paneli HTTPS arkasında tut.

## Beş adım

1. **Yönetici hesabı oluştur.** Sunucuda proje dizininde aşağıdaki komutu çalıştır. Kodu panele gir, en az üç karakterli yönetici adı ve en az sekiz karakterli parola seç. Yeni kod eskisini geçersiz kılar. Kod tek kullanımlıktır ve on dakika sonra veya beş hatalı denemede geçersiz olur. Çok sık deneme yaptıysan yeniden denemeden önce bekle.

   ```sh
   docker compose exec corvus ./Corvus.Api --setup-code
   ```

2. **Sistem kontrollerini incele.** Hub sürümü, saat, SQLite yazma erişimi ve Docker bağlantısı denetlenir. SSH için yerel profil aranır. Bu denetim oturum açmayı denemez. Linux araçları için [ayrı kurulum](host-access.md) gerekir. Hazırlıktan sonra tekrar denetle.
3. **Yerel izinleri seç.** Docker yönetimi, systemd, sunucu terminali ve yönetilen dosyalar kapalı başlar. İstersen hepsini kapalı bırak. Doğrudan Docker soketi salt okunur bağlandığında bile geniş yetki verir. Docker API düzeyinde yazmayı engellemek için [izleme profilini](../docker-compose.monitor.yml) kullan. Süreç durdurmak için ayrıca systemd izni ve açık süreç izin listesi gerekir. Bu seçimler yalnız yerel Hub için geçerlidir. Uzak ajanların kendi izinleri korunur.
4. **İstersen ajan bağla.** [MCP bağlantısı](mcp.tr.md) oluşturmazsan erişim kapalı kalır. Yalnız RAM okumak için `local-host` üzerinde `memory_read` seç. Anahtar yalnız bir kez gösterilir. Tam yetkili bağlantı da kapalı yerel özellikleri açamaz.
5. **Özeti denetle ve Genel Bakış’a geç.** Yarıda bırakırsan yönetici olarak tekrar giriş yap. Tamamladıktan sonra Ayarlar → Hub kurulumu üzerinden izinleri değiştirebilirsin.

## Yükseltmeden önce

Veri birimini, Compose proje adını ve çalışan imajın özetini kaydet. Hub’ı durdurup veri biriminin tamamını yedekle. Yedek üzerinde geri yüklemeyi ayrı bir dizinde sınamadan geçiş yapma. Kayıtlı kullanıcı yoksa ve kimlik doğrulama kapalıysa önce `CORVUS_AUTH_ENABLED=true` ayarla. Mevcut bağlama adresini kontrol et. Ardından yeni imajla başlat ve gerekiyorsa ilk yöneticiyi oluştur. Eski imaja dönerken yeni Hub’ı durdurup önce geçiş öncesi yedeği geri yükle. Yeni şemayı eski imajla açma.

[Ajan kurulum rehberi](ai-setup.tr.md) · [Ekran görüntüleri](../README.tr.md#ilk-kurulum)

## İzin değişiklikleri ve yükseltme

Yerel izinlerdeki her değişiklik, yerel Hub’ı veya gelecekteki tüm sistemleri kapsayan MCP bağlantılarını iptal eder. Gerekli bağlantıları yeniden oluştur. Etkilenen etkin isteklere iptal sinyali gönderilir. Daha önce tamamlanmış işlemler geri alınmaz. Docker yönetimi kapatıldığında yerel otomasyonlar duraklatılır.

Kayıtlı kullanıcısı olan eski kurulumlar bu akışı atlar ve önceki izinlerini korur. Yalnız ortam değişkenleriyle giriş yapılan, kayıtlı kullanıcısı olmayan Hub ilk yönetici kaydı ister. `CORVUS_AUTH_USER` ve `CORVUS_AUTH_PASS` artık başlangıç hesabı sağlamaz. Yeni kurulumlarda `CORVUS_AUTH_ENABLED=true` olmalıdır. Aynı veri birimiyle tek Hub çalıştır.

## API ve kalıcılık

`GET /api/setup/status` oturum açılmadan yalnız ilk kayıt gerekip gerekmediğini bildirir. `POST /api/setup/claim` kod özetini doğrular. Yönetici kaydı, genel kaydın kapatılması, kodun tüketilmesi ve denetim kaydı tek SQLite işlemiyle yapılır. Ham kod kaydedilmez.

Yöneticiler `GET /api/setup/checks`, `PUT /api/setup/policy` ve `POST /api/setup/complete` kullanır. Eski revizyon 409, kullanılamayan bir izni açma isteği 422 döndürür. Çakışmada sayfayı yenile. Kurulum işlemleri MCP kataloğunda sunulmaz.
