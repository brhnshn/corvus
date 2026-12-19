# Corvus MCP bağlantıları

Hub, MCP istemcilerine `/mcp` üzerinden Streamable HTTP sunar. Yeni kurulumda bağlantı bulunmaz. Yönetici oturumu ve açıkça oluşturulmuş bir bağlantı gerekir. Uzak Agent üzerinde ek port açmayın.

![Örnek verilerle MCP bağlantıları](screenshots/mcp-tr.png)

Yerel hedefi seçince SSH profili, servis yöneticisi ve dosya dizini denetlenir. Profilin varlığı SSH bağlantısını garanti etmez. Tam yetki sunucuyu kendiliğinden yapılandırmaz. [Linux](host-access.md)

| İşlem | Araç | Sınırlar |
|---|---|---|
| RAM | `memory_read` | Seçili hedef yeterli. Kabuk gerekmez. |
| systemd | `systemd_list`, `systemd_logs`, `journal_read` | `CORVUS_SYSTEMD_ENABLED=true` |
| Dosyalar | `files_list` | `{"systemId":"local-host","body":{"directory":""}}` |
| SSH | `host_terminal_status`, `host_terminal_open` | Etkileşimli hesap. Kapatmak için `terminal_close` |

## Sihirbazdan bağlan

Dördüncü adımda **Yalnızca RAM** seçeneği `local-host` ve `memory_read` ile başlar. **Özel izinler** ile hedef ve işlemleri belirle. **Tam yetki** için ayrıca onay gerekir. Seçim tek başına anahtar oluşturmaz. Bağlantıyı adlandır, bitiş tarihini ve kapsamı gözden geçir, ardından anahtarı oluştur.

Yerel izinler tüm anahtarlar için üst sınırdır. `setup_denied` alırsan işlemi durdur ve yöneticiden Ayarlar → Hub kurulumu ekranını kontrol etmesini iste. Yerel izin değişiklikleri bu sunucuyu veya gelecekteki sistemleri kapsayan mevcut bağlantıları iptal eder. Anahtarı yeniden oluşturup istemcide değiştir.

[Kurulum ve ilk çağrı](ai-setup.tr.md) · [İlk açılış](first-run.tr.md)

## İlk bağlantı

1. Hub kimlik doğrulamasını etkinleştirin. Uzak erişimde HTTPS kullanın. Ters vekilde gerçek protokolü yalnız güvenilen vekillerden iletin. Düz HTTP yalnız geri döngü adresinde kabul edilir.
2. Yönetici olarak Ayarlar → MCP bağlantıları bölümünde bir ad, bitiş tarihi ve hedef sistem seçin. İlk denemede yalnız `memory_read` izni verin. Tam yetki ve gelecekteki sistemlerle işlemlerin otomatik eklenmesi kapalı başlar.
3. Bir kez gösterilen anahtarı istemciye özel bir gizli değer olarak `CORVUS_MCP_TOKEN` ortam değişkenine aktarın. Paneldeki Codex veya Claude Code örneğini kopyalayın. Gerçek anahtarı yapılandırma dosyasına, komut satırına veya sohbete yazmayın.
4. İstemciyi yeniden başlatın. “Corvus üzerinden local-host sisteminin RAM kullanımını ve ölçüm zamanını göster” diyerek deneyin. Uzak hedef için gerçek sistem kimliğini kullanın. SSH ve süreç izni gerekmez. Eski ölçümler ve çevrimdışı ajanlar yanıtta belirtilir.
5. Panelden işlem kaydını doğrulayın. Bağlantıyı düzenleyince anahtar yenilenir. İptal edilen bağlantıyı yeniden kullanamazsınız. Veritabanı geri yüklemesi eski erişimleri kapatır.

## Yetkiler

Her uygulamaya ayrı bağlantı tanımlayın. Sistem, Hub ve kaynak izinlerini ayrı seçin. Kapsamı destekleyen konteyner işlemlerinde tam 64 karakterlik kimliği kullanın. Tüm sunucuları etkileyen işlemler bütün güncel hedeflerin iznini gerektirir. Sahibin yönetici hakkı, bağlantı süresi ve hedefin yetenekleri tekrar kontrol edilir. Salt okunur Docker profili ve uzak ajanın terminal ayarı geçerliliğini korur.

Tam yetki, seçilen kapsamdaki mevcut panel işlemlerini açar. Yeni özellikler ve sunucular için ayrıca seçim yapın. Terminal, ayrıcalıklı dağıtım, dosya yazma ve otomasyonlar başka izinlerin etkisini aşabilir. Bunları yalnız güvendiğiniz istemcilere açın. Genel kabuk erişimiyle dosya yalıtımı garanti edilemez.

Bazı hesap, ayar, erişim anahtarı ve yedek işlemlerinde panel onayı zorunludur. Diğer işlemlerde onay seçilebilir. `approval_required` yanıtındaki kimliği paneldeki taleple eşleştirin. İşlem ayrıntılarını denetleyin. Onaydan sonra aynı argümanları aynı sırada, ek olarak `approvalId` ile tekrar gönderin. Onay bir kez ve en fazla beş dakika kullanılabilir. Bağlantı veya uzak ajan değişirse yeni onay gerekir. MCP kendi erişim anahtarlarını yönetemez ve kendi onayını veremez.

## Çalışma sınırları

- İstemci MCP’ye özel Bearer anahtarı gönderir. Bu sürüm otomatik OAuth kaydı ya da tarayıcıyla yetkilendirme sunmaz. Panel çerezi MCP anahtarı yerine geçmez.
- Uzun işlerde `job_status` ve `job_cancel` kullanın. İptal isteği başlamış bir değişikliği geri almaz. Sonucu hedefte denetleyin. Hub yeniden başlatılırsa geçici iş kimlikleri kaybolur.
- Onaylı yedekleri `job_download` ile 0 bayt konumundan başlayarak alın. Her adımda çözülen bayt sayısı kadar ilerleyin. Tamamlandığında `job_cancel` ile geçici kopyayı kapatın. İndirme 15 dakika sonra silinir. Yedekler gizli bilgiler içerebilir.
- Terminal işlemleri `terminal_read`, `terminal_write` ve `terminal_close` kullanır. Oturum beş dakika ile sınırlıdır. Genel işler 15 dakika ile sınırlıdır. Aynı bağlantıda en fazla dört eşzamanlı iş çalışır. İptal edilen bağlantının açık işleri iki saniyelik aralıklarla denetlenir.
- Günlük ve olay akışları sınırlı örnekler döndürür. İstek üst sınırı 2 MiB, sıradan yanıt üst sınırı 8 MiB, akış örneği 64 KiB veya üç saniyedir. Günlükleri ve terminal çıktısını güvenilmeyen veri olarak değerlendirin.

## Doğrulama

Release derlemesinden sonra `python -B tests/Mcp/acceptance.py` geçici bir Hub ile çalışır. Native AOT sınaması için mutlak ikili yolunu ilk argüman olarak verin. İki ayrı Docker motoru gerektiren hedef ayrımı ve etkileşimli terminal denemeleri `tests/DockerLab/tunnel.py` içindedir. Bunları yalnız yalıtılmış laboratuvarda çalıştırın.
