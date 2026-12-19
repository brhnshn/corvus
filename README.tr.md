<p align="center">
  <img src=".github/assets/banner.jpg" alt="Corvus Banner" width="100%" />
</p>

<h1 align="center">Corvus</h1>

<p align="center">
  <strong>Docker, erişilebilirlik ve izinli MCP erişimi tek panelde.</strong>
</p>

<p align="center">
  Homelab'ler ve VPS filoları için .NET 10 Native AOT ile yazılmış self-hosted kontrol paneli.
</p>

<p align="center">
  <a href="https://demo.usecorvus.me"><img src="https://img.shields.io/badge/Canl%C4%B1_Demo-demo.usecorvus.me-10b981?logo=googlechrome&logoColor=white" alt="Canlı Demo" /></a>
  <a href="https://usecorvus.me"><img src="https://img.shields.io/badge/Web_Sitesi-usecorvus.me-blue?logo=googlechrome" alt="Web Sitesi" /></a>
  <img src="https://img.shields.io/badge/.NET-10.0_Native_AOT-512BD4?logo=dotnet" alt=".NET 10" />
  <img src="https://img.shields.io/badge/Konteyner-ghcr.io%2Fbrhnshn%2Fcorvus-24292e?logo=github" alt="GHCR Image" />
  <img src="https://img.shields.io/badge/Veritaban%C4%B1-SQLite_+__Dapper.AOT-003B57?logo=sqlite" alt="Veritabanı" />
  <a href="https://github.com/brhnshn/Corvus/actions/workflows/codeql.yml"><img src="https://github.com/brhnshn/Corvus/actions/workflows/codeql.yml/badge.svg" alt="CodeQL" /></a>
  <a href="https://coderabbit.ai"><img src="https://img.shields.io/badge/CodeRabbit-Reviewed-ff5722?logo=coderabbit" alt="CodeRabbit" /></a>
  <img src="https://img.shields.io/badge/i18n-%C4%B0ngilizce_%7C_T%C3%BCrk%C3%A7e-blue" alt="i18n" />
  <img src="https://img.shields.io/badge/Lisans-MIT-blue" alt="License" />
</p>

<p align="center">
  <a href="README.md"><img src="https://img.shields.io/badge/Language-English-blue?style=for-the-badge" alt="English" /></a>
  <a href="README.tr.md"><img src="https://img.shields.io/badge/Dil-T%C3%BCrk%C3%A7e-red?style=for-the-badge" alt="Türkçe" /></a>
</p>

## Corvus 2.0

Sunucu kaynaklarını, konteynerleri ve erişilebilirliği tek Hub üzerinden izle. Uzak makineleri dışarı doğru bağlanan Agent ile ekle. Verileri SQLite biriminde sakla.

![Genel Bakış](docs/screenshots/dashboard-tr.png)

_Görüntüler örnek verilerle oluşturuldu. Genel demo ve son yayımlanan imaj daha eski bir sürümü gösterebilir._

[Konteynerler](docs/screenshots/containers-tr.png) · [MCP](docs/screenshots/mcp-tr.png) · [Mobil](docs/screenshots/mobile-tr.png) · [Mimari](docs/architecture.tr.md) · [Kuzgun](docs/design-system.tr.md)

## Tek Compose dosyasıyla kurulum

Boş bir dizinde `docker-compose.yml` olarak kaydet. Sürümü sabitlemek için `latest` yerine `2.0.0` yaz.

```yaml
services:
  corvus:
    image: ghcr.io/brhnshn/corvus:latest
    container_name: corvus
    restart: unless-stopped
    ports:
      - "${CORVUS_BIND_ADDRESS:-127.0.0.1}:8090:8090"
    environment:
      - CORVUS_PORT=8090
      - CORVUS_DATA_DIR=/data
      - DOCKER_SOCKET=/var/run/docker.sock
      - CORVUS_AUTH_ENABLED=true
    security_opt:
      - no-new-privileges:true
    extra_hosts:
      - "host.docker.internal:host-gateway"
    logging:
      driver: "json-file"
      options:
        max-size: "10m"
        max-file: "3"
    volumes:
      # Docker socket mount:
      # A :ro bind still permits write operations through the Docker API.
      # Restrict API calls through a policy-enforcing proxy for monitoring.
      - /var/run/docker.sock:/var/run/docker.sock
      # Persistent SQLite database volume
      - corvus-data:/data

volumes:
  corvus-data:
```

```sh
docker compose up -d --wait
```

[Yerel paneli](http://127.0.0.1:8090) aç ve uzak erişim vermeden önce ilk yönetici hesabını oluştur. Uzak sunucu için önce kendi bilgisayarında `ssh -N -L 8090:127.0.0.1:8090 kullanici@sunucu` çalıştır. Paylaşılan erişimde HTTPS kullan. Yeni varsayılan adres yalnız yerel bağlantıları kabul eder. Yükseltmeden önce `CORVUS_BIND_ADDRESS` değerini, mevcut vekil yönlendirmesini ve veri birimini kontrol et.

2.0’da yeni kurulum için sunucuda `docker compose exec corvus ./Corvus.Api --setup-code` çalıştır. On dakika geçerli kodla [beş adımı](docs/first-run.tr.md) tamamla. Yerel yönetim izinleri ve MCP kapalı başlar. Mevcut kullanıcıları olan kurulumlar bu akışı atlar.

Docker soketi salt okunur bağlandığında bile sunucuyu değiştirebilir. İzleme için yazmayı engelleyen [soket vekilini](docker-compose.monitor.yml) kullan. Host SSH, systemd ve dosya yönetimi için [Linux erişimini ayrıca etkinleştir](docs/host-access.md).

### İlk kurulum

![Karşılama](docs/screenshots/setup-welcome-tr.png)

<details>
<summary>Beş adımı göster · örnek veriler</summary>

![Yönetici hesabı](docs/screenshots/setup-claim-tr.png)

![Sistem kontrolleri](docs/screenshots/setup-checks-tr.png)

![Yerel izinler](docs/screenshots/setup-permissions-tr.png)

![MCP bağlantısı](docs/screenshots/setup-assistant-tr.png)

![Özet](docs/screenshots/setup-summary-tr.png)

</details>

[Kurulum ve yükseltme](docs/first-run.tr.md) · [Yapay zekâ ajanları için kurulum](docs/ai-setup.tr.md) · [MCP](docs/mcp.tr.md)

## MCP

Ayarlar → MCP bölümünde süreli bağlantı oluştur. Tek hedef seçip yalnız `memory_read` izni ver. Ajandan RAM kullanımını ve ölçüm saatini iste. Tam yetki varsayılan kapalıdır. Sunucu yapılandırması, hesap rolü ve zorunlu onaylar geçerliliğini korur.

[Codex · Claude Code · Streamable HTTP](docs/mcp.tr.md)

### İsteğe bağlı uzak ajan

Her hedefe özel anahtarı ve Hub adresini kullan. Agent dışarıya doğru şu WebSocket yoluna bağlanır `/api/v1/agent/tunnel`.

```bash
docker run -d \
  --name corvus-agent \
  --restart unless-stopped \
  -v /var/run/docker.sock:/var/run/docker.sock:ro \
  -v /proc:/host/proc:ro \
  -v /sys:/host/sys:ro \
  -e CORVUS_HUB_URL=wss://corvus.alanadiniz.com \
  -e CORVUS_NODE_KEY=YOUR_NODE_KEY \
  ghcr.io/brhnshn/corvus-agent:latest
```

## 🎯 Mimari Kapsam ve Felsefe

| Mimari Boyut | Corvus Tasarım Yaklaşımı | Geleneksel Hantal Çözümler |
|:---|:---|:---|
| **Konteyner Ayak İzi** | **Tek ve Bağımsız Konteyner** (~45 MB imaj) | Çoklu konteyner zorunluluğu (Uygulama + DB + Önbellek) |
| **Veritabanı Bağımlılığı**| **Sıfır Harici DB** (Gömülü SQLite WAL, tek `.db` dosyası) | Bazı araçlar ayrı PostgreSQL veya MongoDB ister |
| **Docker Entegrasyonu** | **Soket (tam API erişimi) veya en az yetkili [socket proxy](#seçenek-b-docker-compose-composeyaml)** | Doğrudan, root eşdeğeri soket erişimi |
| **Birleşik Kapsam** | **Konteyner Yaşam Döngüsü + Uptime & SSL + Kamusal Durum Sayfası** | 2-3 farklı bağımsız araca bölünmüş mimari |
| **Yedekleme ve Taşınabilirlik**| **Tek dosya kopyalama veya `VACUUM INTO` anlık görüntü indirme** | Veritabanı dökümleri (`pg_dump`, `mongodump`, volume dışa aktarma) |

---

## 🔬 Native AOT Mühendislik Avantajı

Corvus, modern kurumsal çatıların ağır konteynerler gerektirdiği yanılgısını çürütmek için sıfırdan tasarlandı:

1. **Sıfır CLR Sanal Makine Yükü:** Önceden (`PublishAot=true`) doğrudan optimize edilmiş Linux x64/ARM64 ELF makine koduna derlenir. İmaj içinde JIT derleyicisi, dinamik IL üretimi veya ağır çalışma zamanı metaverileri bulunmaz.
2. **Minimal Temel İmaj:** `mcr.microsoft.com/dotnet/runtime-deps:10.0`.
3. **Agresif Düşük Bellek Optimizasyonları:**
   - Eşzamanlı olmayan iş istasyonu GC'si (`ServerGarbageCollection=false`, `DOTNET_gcConcurrent=0`).
   - Tutucu bellek politikası (`DOTNET_GCConserveMemory=9`).
   - Glibc arena kısıtlamaları (`MALLOC_ARENA_MAX=2`).
   - Her 3 dakikada bir SQLite bağlantı havuzlarını temizleyen ve yerel `malloc_trim(0)` çağırarak serbest belleği anında işletim sistemine iade eden `MemoryTrimmerBackgroundService`.
4. **Write-Ahead Logging (WAL) ile Gömülü SQLite:** Otomatik periyodik veri saklama temizlikleri (`RetentionCleanupService`) ile mikrosaniye düzeyinde okuma/yazma; kontrolsüz disk şişmelerine karşı tam koruma.

---

## ✨ Temel Özellikler

<details>
<summary><strong>Tüm özellik listesini göster</strong> (dağıtımlar, çoklu sunucu, systemd, alarmlar, RBAC, yedekler ve dahası)</summary>

- **🚀 Native AOT Konteyner Dağıtım Merkezi & CI/CD Dağıtım Webhook'u:**
  - **Self-Hosted PaaS Motoru (`DeploymentEngine.cs`):** 5 aşamalı görsel ilerleme çubuğu (`Kuyrukta` ➔ `İmaj Çekiliyor` ➔ `Yeniden Oluşturuluyor` ➔ `Sağlık Kontrolü` ➔ `Canlı`) ile tek tıkla konteyner dağıtımı.
  - **Fail-Fast Ön Çekim Kapısı (%100 Kesintisiz Çalışma Güvencesi):** Yeni imaj katmanları çekilip doğrulanmadan çalışan konteyner asla durdurulmaz veya adı değiştirilmez; registry 401/404 dönerse veya zaman aşımına uğrarsa kesinti yaşanmadan dağıtım derhal durdurulur.
  - **Denetimli geri dönüş.** Tek örnekli geçişte hizmet kısa süre durabilir. Yeni örnek, veri bağlantıları ve sağlık kontrolü doğrulandıktan sonra devir kaydedilir. Yedek bu kayıttan sonra temizlenir.
  - **Çift Hatlı Tamponlama Mimarisi:** Canlı Docker imaj çekim ilerleme satırlarını RAM üzerinden `IEventBroadcaster` ile milisaniyenin altında SSE abonelerine akıtırken, SQLite WAL veritabanı kilitlerini (`SQLITE_BUSY`) önlemek için veritabanına toplu (batch) yazım uygular.
  - **Senkron CI/CD Boru Hattı Kapısı (`&wait=true`):** `POST /api/hooks/deploy/{token}?wait=true` uç noktası HTTP bağlantısını açık tutarak başarıda HTTP 200, başarısızlıkta HTTP 500 döner; böylece GitHub Actions iş akışları harici araçlara gerek duymadan hatayı anında yakalar.
  - **Modüler ANSI Terminali ve Dayanıklı F5 Yeniden Bağlantısı:** Regex arama ve panoya kopyalama özellikli koyu terminal konsolu; `localStorage` üzerinden sayfa yenilense dahi aktif dağıtım akışına sıfır veri kaybıyla yeniden bağlanır.
  - **Sıfır Sürtünmeli CI/CD Webhook Sihirbazı:** Tek tıkla güvenli dağıtım tokeni ve kullanıma hazır GitHub Actions `.github/workflows/deploy.yml` YAML kod şablonu üretir.

- **🌐 Çoklu Sistem Yönetimi Kokpiti ve Uç Ajanı (`/systems`):**
  - **Sıfır Açık Port (Zero-Inbound) Mimarisi:** İzlenen uç sunucular Corvus Hub merkezine şifreli TLS WebSocket (`/api/v1/agent/tunnel`) üzerinden dışa doğru (outbound) bağlanır; uç sunucuda hiçbir port açmaya veya güvenlik duvarı kuralına gerek kalmaz.
  - **Ultra Hafif Uç Ajanı (`src/Corvus.Agent`):** <10 MB RAM harcayan, doğrudan Linux `/proc` dosya sisteminden CPU, RAM, Disk ve Ağ telemetrisi toplayan .NET 10 Native AOT ikili paketi.
  - **Sıfır Tahsisli In-Memory Ring Buffer:** 128 baytlık unmanaged struct ile RAM'de 60 telemetri noktasını (3 dakika) tutar (sunucu başına ~7.2 KB RAM) ve her 60 saniyede bir toplu olarak diske yazar.
  - **100ms Uyarlanabilir Sistemler SSE Akışı (`/api/systems/{id}/stream`):** Sıfır sorgu döngüsü (polling) ek yüküyle gösterge paneline anlık canlı telemetri akışı sağlar.
  - **Tünel Üzerinden Uzaktan Docker Orkestrasyonu:** Farklı VPS veya sunuculardaki konteynerleri (`start`, `stop`, `restart`, `logs`) doğrudan Corvus arayüzünden yönetin.
  - **1 Tıkla Sunucu Kaydı:** Kriptografik güvenli token (`crv_live_...`) içeren tek satırlık Docker çalıştırma komutu üretimi.
- **⚙️ Linux systemd ve günlükler**
  - Hub veya seçilen ajandaki servisleri inceleyin. Yöneticiler servisleri yönetebilir ve günlükleri okuyabilir.
  - **Canlı izle** her yanıttan iki saniye sonra yeni kayıtları sorgular. Sorguları durdurmak için izlemeyi durdurun veya pencereyi kapatın.
- **📝 Compose düzenleyicisi**
  - YAML veya `.env` düzenlemeden önce hedef adını ve kimliğini kontrol edin. Düzenleyici değiştirdiği her dosyanın `.bak` yedeğini alır.
  - Önce kaydedin, sonra dönen sürümü Docker Compose ile uygulayın. İşlem kesilirse yeniden denemeden önce projenin durumunu kontrol edin.
- **⌨️ Genel Komut Paleti (`Ctrl+K` / `Cmd+K`) & Mikro-Animasyonlar:**
  - **Sıfır Bağımlılıklı Bulanık Arama (`fuzzySearch.ts`):** Hafif harf dizisi eşleme algoritması ile tüm sayfalara, konteynerlere, hızlı eylemlere ve ayarlara anında erişim.
  - **Tam Klavye Gezinmesi:** Ok tuşları (`↑`/`↓`/`Enter`) ve doğrudan kısayollar (`G D` Genel Bakış, `G C` Konteynerler, `G S` Sistemler, `G A` Olay Geçmişi, `R` Yenile).
  - **Akıcı Mikro-Geçişler (`PageTransition.tsx`, `useAnimatedNumber.ts`, `Skeleton.tsx`):** `prefers-reduced-motion` uyumlu 180-220ms yay fiziği geçişleri, yumuşakça akan canlı metrik sayaçları ve modern shimmer iskelet göstergeleri.
- **📜 Olay Geçmişi & Denetim Zaman Çizelgesi (`/activity`):**
  - **Yapısal Olay Kayıt Motoru (`015_activity_logs.sql`):** Konteyner yaşam döngüsü değişimleri (başlatma, durdurma, yeniden başlatma), metrik eşik alarmları ve yönetici eylemleri için kalıcı kayıt.
  - **Kuyruk Tipi Asenkron Yazma Hattı (`ActivityLogService.cs`):** `System.Threading.Channels` ile ana istek akışına sıfır gecikme maliyeti getiren tamponlu arka plan kayıt mekanizması ve otomatik saklama süresi temizliği.
  - **Kronolojik Zaman Çizelgesi Arayüzü (`ActivityTimeline/`):** Olay kategorilerine (`container`, `alert`, `security`, `service`, `system`) göre filtreleme, kaynak bazlı arama ve detaylı JSON veri görüntüleme.
- **🚨 Proaktif Metrik Eşik Alarm Motoru:**
  - **Kullanıcı Tanımlı Eşik Kuralları (`014_alert_rules.sql`):** Ayarlanabilir ihlal süresi ve spam önleyici cooldown süreleriyle CPU, RAM ve Disk % eşikleri belirleme.
  - **Arka Plan Kayan Pencere Değerlendiricisi (`ThresholdEvaluatorService.cs`):** 20 saniyede bir periyodik değerlendirme ile anlık sıçramalarda sahte alarmları (flapping) engelleyen akıllı izleme.
  - **Çok Kanallı Bildirim İletimi:** Eşik aşımı ve `[DÜZELDİ]` toparlanma durumlarında Discord, Telegram, Slack, SMTP, Ntfy ve Webhook kanallarına gerçek zamanlı bildirim.
- **[Kuzgun](docs/design-system.tr.md)** · Tek koyu tema, ortak kontroller ve iki genel bakış düzeni.
- **🔐 3 Seviyeli Rol Tabanlı Yetkilendirme (RBAC) & Güvenlik Zırhı:**
  - Granüler `admin` (tam sistem yetkisi), `operator` (konteyner ve yığın operasyonları) ve `viewer` (salt okuma denetimi) rolleri ile `CorvusAuthFilter` koruması.
  - **Zero-Trust Ağ Koruması & SSRF Savunması (`SsrfGuard`):** Uptime kontrolleri ve webhook isteklerinde AWS/GCP/Azure Cloud Metadata (`169.254.169.254`), IPv6 link-local ve DNS rebinding saldırılarını ağ seviyesinde engeller.
  - **Kapalı Kayıt & Güvenli İlk Kurulum:** İlk kurulumda ilk kullanıcı güvenle admin yapılır ve açık kayıt otomatik kapatılır; hassas sistem token'ları ve bildirim sırları (`smtp_pass`, webhook URL'leri) API yanıtlarında dinamik olarak maskelenir.
  - **Kalıcı Oturum Deposu (`user_sessions` tablosu):** Konteyner yeniden başladığında veya güncellendiğinde oturumun düşmesini önler; bellek üzerinde mikrosaniye seviyesinde doğrulama hızını korur.
  - Bağımsız modüler **Profil ve Güvenlik Sayfası** (`/profile`): Şifre değiştirme, 2FA yönetimi ve 3 seviyeli kullanıcı yetkilendirme paneli.
  - Merkezi `corvus_unauthorized` oturum düşüş yakalayıcısı ve kesintisiz modül tazeleyicisi (`lazyWithRetry` & `ChunkErrorBoundary`).
- **📱 Mobil Cam Altbar (Mobile Glass Bottom Navigation):**
  - Tablet ve mobil ekranlar için özel tasarlanmış, kayan göstergeli ve genişleyen 7 sekmeli buzlu cam (frosted glass) alt gezinti çubuğu (`BottomNav.tsx`).
  - Ekran alanını daraltan eski mobil üst bar ve hamburger çekmece menüsü kaldırılarak tam ekran temiz mobil deneyim.
- **🌍 Çift Dilli & Compile-Time Çoklu Dil (i18n):**
  - Harici kütüphane ek yükü olmayan (~1.2 KB), derleme anında tip korumalı (`DeepStringify`) yerli React 19 Context.
  - Varsayılan İngilizce (`en`), %100 eksiksiz Türkçe (`tr`) ve anında geçiş sağlayan dil seçici.
  - Arka plan bildirim kanallarının (Discord, Telegram, Ntfy, Webhook) seçili sistem diline göre otomatik senkronizasyonu.
- **🧠 Dahili In-Memory Micro-Cache & Agresif Bellek Sıkıştırma (Memory Trimmer):**
  - 2.5–10 saniyelik sıfır-tahsisli dahili önbellekleme: Sekmeler arası hızlı geçişlerde Docker soket ve SQLite sorgu yükünü %90 azaltarak bellek sıçramalarını önler (<150 KB bellek maliyeti).
  - N+1 yerine tek sorguda çalışan `one-shot=true` ve kayan pencere (sliding delta) CPU motorlu toplu metrik uç noktası (`GET /api/containers/stats-summary`), Docker'ın 1 saniyelik uykusunu kaldırarak 100ms altı anlık yanıt sağlar.
  - **MemoryTrimmerBackgroundService:** Her 3 dakikada bir SQLite bağlantı havuzlarını temizler (`ClearAllPools`), `PRAGMA wal_checkpoint(TRUNCATE);` ile WAL boyutunu 0 byte'a çeker, Gen 2 agresif sıkıştırmalı GC'yi tetikler ve Linux libc `malloc_trim(0)` ile serbest kalan bellek sayfalarını doğrudan işletim sistemine iade eder.
  - **Non-Concurrent Workstation GC** (`DOTNET_gcConcurrent=0`) ve `DOTNET_GCConserveMemory=9` ile RAM'i boşta ~20-30 MB bandında kilitler.
  - **RetentionCleanupService:** Günlük temizlik sonrasında otomatik `VACUUM;` çağırarak silinen verilerin freelist alanlarını host diskine geri kazandırır.
- **🚀 Çift Modlu Servis Başlatıcı & Akıllı Konteyner Senkronizasyonu:**
  - **Akıllı Otomatik Keşif:** Docker socket (`/var/run/docker.sock`) üzerinden konteynerleri tespit eder. `_inspectCache` ile değişmeyen konteyner ortam değişkenlerini önbelleğe alır; `ComputeFingerprint` algoritmasıyla durum değişmediğinde gereksiz SQLite yazma transaction'larını tamamen atlar.
  - **Manuel Servisler:** Harici URL'leri, yerel servisleri veya IoT uç noktalarını el ile tanımlayabilme.
  - **Görsel Sıralama:** Servisleri yukarı/aşağı butonlarıyla kalıcı olarak sıralayabilme (`display_order`).
- **🛡️ Gelişmiş 3 Durumlu Dayanıklılık ve Sağlık Motoru:**
  - `healthy` ➔ `degraded` ➔ `down` durum makinesi: Anlık ağ dalgalanmalarında panik false-alarmı üretmez; 3 ardışık başarısızlıktan sonra gerçek arıza alarmı üretir.
  - `Parallel.ForEachAsync` ile onlarca servisi darboğazsız eşzamanlı denetler.
  - Konteyner loopback ağını otomatik çözümler (`host.docker.internal` / varsayılan bridge gateway yönlendirmesi).
- **⏱️ Genişletilmiş Uptime, ICMP Ping & SSL Erken Uyarısı:**
  - **ICMP Ping Denetimi:** HTTP portu bulunmayan sunucular, router'lar ve IoT cihazlar için `System.Net.NetworkInformation.Ping` ile asenkron paket gecikmesi (RTT) ve erişilebilirlik takibi (`checkType: 'ping'`).
  - **Proaktif SSL/TLS Erken Uyarısı:** Sertifika bitimine 14 ve 7 gün kala Discord, Telegram, Ntfy ve Webhook kanallarına otomatik erken uyarı bildirim motoru; günlük seviye tabanlı debounce hafızası.
  - **Kullanıcı Kontrollü (Opt-in) Uptime & Canlı Bağlantı Testi:** Keşfedilen konteynerler havuzunda tek tıkla **"Yalnızca Web/Domain"** filtresiyle harici URL'si olan servisleri listeleme; dahili "Bağlantıyı Sına" (`POST /api/uptime/test-connection`) butonuyla anlık yanıt süresi ve HTTP/TCP/ICMP durumunu test ederek onaylama.
  - **Etkileşimli Yanıt Süresi Rozetleri:** Son kontrollerde yanıt sürelerini renkli eşiklerle (<200ms yeşil, 200-500ms sarı, >500ms kırmızı) anında görselleştirme.
  - **Ters Vekil (Reverse Proxy) Otomatik Algılama:** Traefik kuralları (`Host(...)`), Caddy etiketleri, `VIRTUAL_HOST`, `LETSENCRYPT_HOST` ve konteyner ortam değişkenleri (`NEXT_PUBLIC_SITE_URL`, `SITE_URL`, `APP_URL`) taranarak yerel `localhost` yerine gerçek alan adlarını otomatik bağlama.
  - **Gelişmiş Monitör Parametreleri (`AdvancedCheckOptions`):** Servis bazında bağımsız kontrol sıklığı (`check_interval`: 10s-300s), özel zaman aşımı (`timeout_seconds`), başarısızlık toleransı (`max_retries` / `retry_interval`), SSL hatalarını yoksayma (`ignore_tls`), kabul edilen HTTP durum kodları (`accepted_status_codes`, örn: `200-299, 401`) ve HTTP yöntemi (GET/POST/HEAD).
  - **Dahili Konteynerler İçin Yerel Docker Uptime Takibi:** Web portu açmayan dahili servisler için doğrudan Docker Engine API üzerinden konteyner çalışma/sağlık durumu denetimi (`checkType: 'docker'`).
- **🦅 Özgün Vektör Marka Kimliği (Hex Sentinel):**
  - Docker konteyner altıgeni, Corvus **C** monogramı ve nöbetçi karga siluetini birleştiren saf geometrik logo kimliği.
  - Sektör standartlarında çok katmanlı `favicon.ico`, modern tarayıcılar için saf vektör `favicon.svg`, PWA manifestosu ve kapsamlı marka kılavuzu (`docs/branding/BRAND_GUIDELINES.md`).
- **💾 Çift Yönlü Yedekleme Yönetimi & Felaket Kurtarma:**
  - **Dahili Anlık Yedekleme İndirme:** Kilitlenmesiz, tutarlı SQLite `VACUUM INTO` veritabanı yedeğini tek tıkla indirme (`GET /api/backup/download`) ve Dashboard istatistiklerini SSE ile canlı güncelleme.
  - **Harici Yedekleme Bildirimi:** Dinamik token oluşturucu ve otomatik yapılandırılmış `curl` şablonları ile host yedekleme araçları (`restic`, `borg`, cron) entegrasyonu.
- **🧹 Esnek Veri Saklama Süresi & Disk Telemetrisi:**
  - Hazır saklama periyotları: 7 gün, 15 gün, 30 gün (önerilen), 60 gün, 90 gün, 180 gün, 365 gün veya **Sınırsız (0)**.
  - **Akıllı 24 Saatlik Retention & 365 Günlük Özet:** 24 saatten eski durum değiştirmeyen olağan kontrolleri temizlerken (`is_transition = 0`), durum değişim anlarını (`is_transition = 1`) ve 365 günlük hafif yıllık özetleri (`uptime_daily_stats`) korur.
  - Sınırsız mod seçildiğinde disk büyümesi ve yedekleme süresi hakkında bilgilendirici akıllı uyarı.
  - SQLite dosya ve WAL boyutunu canlı takip etme (`GET /api/settings/db-stats`).
  - Veritabanı ayarını dinamik dinleyen ve temizlik sonrası `PRAGMA optimize;` çalıştıran `RetentionCleanupService`.
- **🖥️ Bağımsız Konteyner Teşhis & Detay Paneli (`/containers/:id`):**
  - **Tam Ekran Komuta Merkezi:** Konteyner inceleme, canlı telemetri, loglar, web terminali ve kaynak yönetimi deneyimi kısıtlı modal pencerelerden çıkarılarak doğrudan URL ile erişilebilir, yer imlerine eklenebilir ve derin bağlantılı (`?tab=`) bağımsız bir kontrol merkezine dönüştürüldü (`pages/ContainerDetail/`).
  - **Tarihsel Telemetri Zaman Serisi Grafikleri (`ContainerHistoricalCharts.tsx`):** `ObsidianAreaChart` grafikleriyle çalışan konteynerin anlık ve geçmiş CPU yükünü (% vCPU) ve bellek kullanım eğilimini dinamik degrade renkler ve araç ipuçlarıyla görselleştirme.
  - **Büyük/Küçük Harf Toleranslı Normalleştirilmiş Veri Katmanı (`inspectHelpers.ts`):** Docker daemon'ın PascalCase çıktıları ile istemci tarafındaki camelCase eşleşmesini güvenceye alarak Ortam Değişkenleri (`Env`), Dışa Açılan Portlar, Docker Ağları ve Depolama Bağlama Noktalarını (`Mounts`) eksiksiz haritalama.
  - **Sıfır Kesintili Canlı Kaynak Güncelleme (`POST /api/containers/{id}/update`):** Konteyneri durdurmadan veya yeniden başlatmadan canlı CPU kotası (`NanoCpus`), RAM limiti (`Memory`) ve Yeniden Başlatma İlkesi (Restart Policy) değiştirme.
  - **Entegre Canlı Log İzleyici & xterm Web Terminali:** Tam ekran xterm.js tabanlı etkileşimli kabuk (`TerminalTab.tsx`) ve kelime arama filtreli, otomatik kaydırmalı SSE log akışı (`LogsTab.tsx`).
- **⚡ Akıcı Satır Tıklama Geçişi & Hızlı Eylemler Çubuğu (`ContainerQuickActions.tsx`):**
  - **Tüm Satıra Tıklanabilir Doğrudan Gezinme (`ContainerRow.tsx`):** 3 nokta menüsüyle uğraşma zorunluluğu kaldırılarak tüm satır tıklanabilir hale getirildi (`hover:bg-white/[0.08] active:scale-[0.998] transition-all`); akıcı mikro-geçişle doğrudan `/containers/:id` sayfasına yönlendirir.
  - **Satır Üstü Hızlı Eylemler Çubuğu:** Tablo satırlarına doğrudan tek tıkla Canlı Loglar (`FileText`), Konteyner İnceleme (`Info`), Telemetri ve Kaynaklar (`Activity`) ve Web Terminali (`Terminal`) sekmesini açan kompakt aksiyon seti.
  - **Tıklanabilir Yayınlanan Portlar:** Dışa açılan portlar (`host:port ↗`) yeni tarayıcı sekmesinde doğrudan açılabilir köprü bağlantılarına dönüştürüldü.
- **📦 OCI Registry İmaj Takipçisi & Digest İzleyici (Image Sentinel):**
  - **Sıfır Bant Genişliği Tüketimiyle Güncelleme Tespiti (`OciRegistryClient.cs`):** Docker Hub, GitHub Container Registry (GHCR) ve Quay üzerinde `/v2/{repo}/manifests/{tag}` adreslerine sıfır gövdeli HEAD istekleri atarak büyük imaj katmanlarını indirmeden üst sürüm olup olmadığını tespit eden istemci.
  - **İmaj güncellemesi** `POST /api/containers/{id}/recreate` yerel konteyneri yeni imajla değiştirmeyi dener. İşlem sırasında hizmet kesintisi olabilir. Dağıtım durumunu ve sağlık sonucunu kontrol edin.
- **📝 Compose projeleri**
  - Yöneticiler seçilen Linux ajanının yönettiği mevcut projeleri düzenleyebilir. Proje başlığından grubu başlatabilir, durdurabilir veya yeniden başlatabilirler.
- **🛡️ Olay Güdümlü Kendi Kendini Onarma (Auto-Healing) & Gelen Dağıtım Webhook'ları:**
  - **Döngü Korumalı Otomatik Kurtarma (`AutoHealingService.cs`):** Sıfır olmayan çıkış koduyla çöken konteynerler anında tespit edilip yeniden başlatılır; kayan pencere algoritmasıyla (15 dakikada en fazla 2 deneme) sonsuz flapping döngüleri engellenir.
  - **Çok Kanallı Kurtarma Alarmları (`NotificationService.cs`):** Başarılı otomatik kurtarmalarda Discord, Telegram, Slack, SMTP, Ntfy ve Webhook kanallarına anında bildirim gönderilir.
  - **Sabit Zamanlı Gelen Dağıtım Webhook'u (`DeployWebhookEndpoints.cs`):** CI/CD boru hatları için `POST /api/hooks/deploy/{token}` uç noktası; zamanlama saldırılarına karşı `CryptographicOperations.FixedTimeEquals` ile doğrulanır.
- **🪵 Etkileşimli Web Terminali (Exec Shell) & Canlı Log Akışı:**
  - **Tarayıcı İçi Web Terminali (`/bin/bash` -> `/bin/sh` -> `/bin/ash` -> `sh`):** Ekstra ajan veya arka plan süreci kurmadan çalışan Docker konteynerlerine doğrudan interaktif kabuk erişimi (`ArrayPool<byte>` ile sıfır bellek tahsisatlı, 8 KB sabit tamponlu WebSocket proxy).
  - Windows pipe kilitlenmeleri çözülmüş, anlık stdin akış boşaltmalı (`FlushAsync`), dinamik UTF-8 el sıkışmalı, tam ANSI 256 renk (`TERM=xterm-256color`) ve sıkı RBAC koruması (`[RequireAdmin]`, 403 Forbidden).
  - Docker stdout/stderr akışları için sıfır bellek ayırmalı (zero-alloc) ayrıştırıcı (`DockerLogDemuxer.cs`).
- **⚡ Güvenli Kuru Çalıştırmalı Sistem Temizliği (System Prune):**
  - **Güvenli Disk Temizliği (`SystemPruneModal.tsx`):** Docker `GET /system/df` ile disk analizini önceden yaparak kazanılacak alanı hesaplar; Durdurulmuş Konteynerler, Kullanılmayan İmajlar, Yetim Volumeler (veri kaybı uyarılı) ve Build Cache kalemlerini tablo tablo seçtirerek güvenle temizler (`POST /api/containers/prune/selective`).
- **🔔 Çok Kanallı Alarm Motoru & Dalgalanma (Flapping) Koruması:**
  - Sekmeli yapılandırma: **Discord**, **Telegram**, **E-posta (SMTP)**, **Slack Webhook**, **Ntfy / Gotify** ve **Özel Webhook** kanalları.
  - **Akıllı Dalgalanma Engelleme (`IFlappingDetector`):** Hızlı durum değişimlerinde alarm kirliliğini ve yorgunluğunu önler; tek bir Dalgalanma Uyarısı (Amber) ve Kararlılık/Kurtarma (Yeşil) bildirimi gönderir.
  - Çip/etiket tabanlı çoklu alıcı e-posta girişi (`EmailRecipientInput`), regex e-posta doğrulaması ve panodan toplu yapıştırma desteği.
- **📉 Zaman Serisi Seyreltme & Tarihsel Özetler (Hourly Rollup):**
  - 15 saniyelik ham metriklerin (`system_metrics`) saatlik ortalama özet kayıtlarına (`system_metrics_hourly`) otomatik dönüştürülmesi.
  - İkili veri saklama stratejisi: Yüksek çözünürlüklü ham veriler 7 gün saklanırken saatlik özetler 365 gün boyunca tutulur.
  - Veri boşluğu oluşturmayan birleşik SQLite CTE sorguları ile `30 Gün`, `90 Gün` ve `1 Yıl` zaman aralıklarında milisaniyelik akıcı grafikler.
- **🏷️ Ortam Etiketleri & Kategori Gruplama (Tags):**
  - Servis ve konteynerleri ortam etiketlerine göre (örn. `Prod`, `Staging`, `Database`, `Internal`, `API`) serbestçe etiketleyebilme ve gruplayabilme.
  - Modüler `TagBadge` (deterministik pastel renk algoritması ve anlamsal ortam ön ayarları), `TagInput` (Enter/virgül ile ekleme, çip rozetler, hızlı öneriler) ve `TagFilterBar` (anlık sayaçlı tek tıkla çoklu etiket filtreleme çubuğu).
  - Docker konteyner etiketlerinden (`corvus.tags`, `environment`, `env`, `com.docker.compose.project`) otomatik etiket türetimi.
  - Kalıcı geçersiz kılma (override) koruması: Docker servislerine atanan etiketler SQLite `service_overrides` tablosunda korunur ve periyodik container keşif döngülerinde kaybolmaz.
- **⏱️ Genişletilmiş Uptime & SSL Takibi:**
  - **Kullanıcı Kontrollü (Opt-in) Uptime & Canlı Bağlantı Testi:** Docker'dan keşfedilen konteynerler kontrolsüzce pinglenmez; Uptime ekranında keşfedilenler havuzunda listelenir. Kullanıcı hedef adresi ve kontrol türünü belirler, dahili "Bağlantıyı Sına" (`POST /api/uptime/test-connection`) butonuyla anlık yanıt süresi ve HTTP/TCP durumunu test ederek onaylar.
  - **Ters Vekil (Reverse Proxy) Otomatik Algılama:** Traefik kuralları (`Host(...)`), Caddy etiketleri, `VIRTUAL_HOST`, `LETSENCRYPT_HOST` ve konteyner ortam değişkenleri (`NEXT_PUBLIC_SITE_URL`, `SITE_URL`, `APP_URL`) taranarak yerel `localhost` yerine gerçek alan adlarını otomatik bağlama.
  - **Gelişmiş Monitör Parametreleri (`AdvancedCheckOptions`):** Servis bazında bağımsız kontrol sıklığı (`check_interval`: 10s-300s), özel zaman aşımı (`timeout_seconds`), başarısızlık toleransı (`max_retries` / `retry_interval`), SSL hatalarını yoksayma (`ignore_tls`), kabul edilen HTTP durum kodları (`accepted_status_codes`, örn: `200-299, 401`) ve HTTP yöntemi (GET/POST/HEAD).
  - **Konteyner ve Servis Uç Noktası Düzenleme:** Hem Servisler hem de Uptime ekranlarından açılan bağımsız modüler düzenleme penceresi ile erişim adresi, özel sağlık endpoint'i (`/api/health`), TCP portu veya Docker daemon kontrol türü tanımlama. Yapılandırmalar `service_overrides` tablosunda kalıcı olarak saklanır.
  - **Dahili Konteynerler ve Agent'lar İçin Yerel Docker Uptime Takibi:** Web portu açmayan dahili servisler (örn. `internal-agent`, `cloudflared`, `local-dns`) için Docker Engine API üzerinden konteyner çalışma/sağlık durumu denetimi (`checkType: 'docker'`); eksiksiz yeşil SLA barı ve kontrol kaydı.
  - **HTTP/HTTPS & TCP Port Ping:** Veritabanları, SSH veya oyun sunucuları gibi HTTP dışı servisler için soket seviyesinde bağlantı testi.
  - **SSL Sertifika Bitiş Süresi:** SSL kalan gün sayısını ve sertifika sağlayıcısını otomatik takip eder; bitime 14 gün kala uyarı üretir.
- **💀 Dead Man's Snitch (Periyodik Push Monitörü):**
  - Cron görevlerini ve yedekleme script'lerini (`borg`, `restic`, bash) izleme.
  - Beklenen periyot (örn. 24 saatte bir) ve tolerans süresi tanımlayabilme; sinyal gelmediğinde otomatik alarm oluşturma.
- **🌐 Genel Durum Sayfası (Public Status — Doğrudan Aktif & Kesinlikle Opt-in):**
  - **Doğrudan Erişim (`/status`):** Genel ayarlardan açma/kapama toggle'ı gerekmeksizin halka açık servisler için her zaman hazırdır.
  - **Kesinlikle Opt-in (Seçmeli):** Servisler asla otomatik olarak durum sayfasına sızmaz; yalnızca kullanıcının açıkça `is_public` ve `is_uptime_enabled` olarak işaretlediği servisler listelenir.
  - **Son 30 Kontrolün Etkileşimli Durum Çubukları:** Her servis için yanıt süresi (ms), kontrol zamanı ve durum rozetlerini canlı tooltip'lerle sunan etkileşimli 30 denetim çubuğu (`RecentChecks`).
  - **Kategori Bazlı Açılır/Kapanır Akordeon Grupları:** Servisleri kategorilerine göre düzenler, grup sağlık rozetleri ve toplu açma/kapama desteği sunar.
  - **Sistem Duyuruları & Planlı Bakım Afişleri:** Yönetici paneli olay yönetim sekmesinden oluşturulan aktif arıza, araştırma ve planlı bakım duyurularını (`service_incidents`) ziyaretçilere anında duyurur.
  - **Hafif Yıllık SLA Özeti:** 365 günlük günlük istatistik özeti tablosu (`uptime_daily_stats`) ile minimum disk alanıyla uzun vadeli SLA takibi sağlar.
- **🛡️ Sertleştirilmiş Kimlik Doğrulama, Zero-Trust SSO & DoS Koruması:**
  - **600k İterasyonlu PBKDF2 (OWASP 2023) & Tuzlama:** 16-byte kriptografik rastgele tuz ve PBKDF2-HMAC-SHA256 parola hashleme; eski ve düşük iterasyonlu parolalar için şeffaf otomatik rehash desteği; en az 8 karakterlik parola politikası.
  - **Brute-Force & CPU DoS Koruması:** 1 dakika içinde 5 başarısız denemede otomatik 1 dakikalık IP/kullanıcı bazlı geçici kilitleme (`HTTP 429`).
  - **Ters Vekil (Reverse Proxy) Güvenliği:** `CORVUS_TRUST_PROXY_HEADERS` opt-in ve IP whitelist doğrulamasıyla sahte başlık (`Remote-User`, `Tailscale`, `Cloudflare Access`, `X-Forwarded-User`) spoofing engellemesi; başlıklar yalnızca doğrudan bağlanan vekil loopback ise veya `CORVUS_TRUSTED_PROXIES` listesindeyse kabul edilir.
  - **Güvenilir Ters Vekiller:** `X-Forwarded-For` / `X-Forwarded-Proto` yalnızca loopback ve özel ağlardan (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `fc00::/7`) kabul edilir; Docker ağındaki ters vekil ek ayarsız çalışır, doğrudan bağlanan istemci IP'sini taklit ederek hız sınırını atlatamaz. Özel ağ varsayılanının yerine geçmesi için `CORVUS_KNOWN_PROXIES` (virgülle ayrılmış IP/CIDR, örn. `CORVUS_KNOWN_PROXIES=172.18.0.0/16`) tanımlanabilir; loopback her zaman güvenilirdir.
  - **Sertleştirilmiş CORS:** Kimlik bilgisi içeren istekler yalnızca tanımlı `CORVUS_ALLOWED_ORIGINS` veya yerel geliştirme ortamına izin verir.
  - **Modern Giriş Arayüzü:** Şifre göster/gizle ikonu, şifre yöneticisi (`autoComplete`) uyumu ve Docker `.env` hesabı alternatifi.
- **📱 Mobil ve Tablet Uyumlu Komuta Merkezi:**
  - 2 kolonlu optimize KPI kartları, tam genişlikte Disk Durumu çubuğu ve yan yana 2 kolonlu konteyner paneli.
  - Slide-over drawer menüsü, sabit mobil üst başlık, duyarlı tablo ve kart görünümleri.
- **🔄 Otomatik Semantik Sürüm & Güncelleme Kontrolü:**
  - GitHub Releases API ile dinamik sürüm karşılaştırması (`GET /api/version`) ve yeni sürüm çıktığında doğrudan bildirim.
- **⚡ Yüksek Performans & Optimizasyon:**
  - SQLite WAL modu, `PRAGMA busy_timeout = 5000;`, `PRAGMA synchronous = NORMAL;`, `PRAGMA cache_size = -2000;`.
  - Çok iş parçacıklı bellek şişmesini engelleyen konteyner seviyesinde glibc arena sınırlaması (`MALLOC_ARENA_MAX=2`) ve akış tabanlı HTTP başlık okuması.
  - Zaman serisi telemetri tablolarında kompozit performans indeksleri (`004_performance_indexes.sql`).
  - Sayfalar `React.lazy` ve Vite ile gerektiğinde yüklenir.

</details>

---

## Yönetim araçlarını etkinleştirme

### SSH

[İsteğe bağlı Linux sunucu erişimi](docs/host-access.md) ayrı SSH hesabı, systemd ve yönetilen dosya dizini hazırlar. Varsayılan olarak kapalıdır.

Yönetici, açıkça yapılandırılan sunucularda Terminal sekmesinden SSH oturumu açabilir. Her hedefin anahtarı ve sunucu kimliği ayrıdır. Kurulum için [SSH rehberine](docs/ssh.md) bakın.

### Linux

Yöneticiler Sistem sayfasından hedefteki süreçleri, dosya sistemlerini, cron ve systemd zamanlayıcılarını inceleyebilir. Süreç durdurma ve zamanlayıcı denetimi açık izin gerektirir. [Ayarlar](docs/system-tools.md).

### Docker

Docker envanterinde imaj çekme, birim ve ağ oluşturma, ağ bağlantıları ve onaylı silme işlemleri kullanılabilir. Hedef ve yönetici izinleri her işlemde kontrol edilir.

### SQLite

Yedekler bölümünde Hub SQLite anlık kopyaları oluşturulabilir, doğrulanabilir ve geri yükleme için hazırlanabilir. [Kurtarma rehberi](docs/backups.md).

### Otomasyon

Belirli bir hedefe ve konteynere bağlı otomasyonlar zamanlanabilir. Etkinleştirme, elle çalıştırma ve çalışma geçmişi eklendi. [Zamanlama ve geri yükleme](docs/automations.md).

### Dosyalar

Dosya yöneticisi yalnız açıkça tanımlanan özel dizinde çalışır. [Kurulum](docs/files.md).

### Arayüz

Mobil menü, tema, ortak formlar ve yönetici bağlantıları tüm ekranlarda tutarlı hale getirildi.

---

## 🏗️ Mimari Şema

```
Corvus Mimarisi:
┌────────────────────────────────────────────────────────┐
│               Corvus Web Dashboard                    │
│   (React 19 + TypeScript + Tailwind v4 + daisyUI 5)   │
│   [Sayfalar: Dashboard, Servisler, Konteynerler,      │
│     Uptime, Metrikler, Ayarlar, Canlı Durum (/status)] │
└───────────────────────────┬────────────────────────────┘
                            │ REST API + SSE Akışı (/api/stream/events)
┌───────────────────────────▼────────────────────────────┐
│               Corvus Core Engine                       │
│       ASP.NET Core Minimal API (.NET 10 Native AOT)     │
├───────────────────────────┬────────────────────────────┤
│  Docker REST API Client   │  SQLite + Dapper.AOT       │
│  (SocketsHttpHandler)     │  (DbUp Migrations 001-006) │
├───────────────────────────┴────────────────────────────┤
│  Çekirdek Servisler:                                   │
│  - DockerLogDemuxer (Sıfır bellek tahsisli log demux)  │
│  - NotificationService (Discord, Telegram, Ntfy, Web)  │
│  - EventBroadcaster (SSE için Channel<ServerEventDto>) │
│  - AuthService (Zero-Trust SSO + Session Cookies)      │
├────────────────────────────────────────────────────────┤
│  Arka Plan Servisleri:                                 │
│  - ContainerDiscoveryService (10s)                     │
│  - SystemMetricsCollector (15s)                        │
│  - UptimeCheckerService (TCP Ping, SSL, Snitch - 60s)  │
│  - RetentionCleanupService (24h)                       │
└────────────────────────────────────────────────────────┘
```

---


## 🏷️ Docker Konteyner Etiketleri (Labels)

Konteynerlerinizi Docker Compose dosyalarınızda Corvus etiketleri ile tanımlayabilirsiniz:

```yaml
labels:
  - "corvus.name=Nextcloud Hub"
  - "corvus.category=Bulut Depolama"
  - "corvus.description=Kişisel dosya senkronizasyonu"
  - "corvus.url=https://cloud.example.com"
  - "corvus.healthcheck=https://cloud.example.com/status.php"
  - "corvus.icon=cloud"
  - "corvus.ignore=false"
```

---

## 📡 API Uç Noktaları Özeti

| Metot & Yol | Açıklama |
|---|---|
| `GET /api/dashboard/summary` | Konsolide KPI ve durum özeti |
| `GET /api/services` | Servis kataloğu, sıralama ve SSL bilgileri |
| `PUT /api/services/reorder` | Servislerin görsel sıralamasını kaydeder |
| `GET /api/status-page` | Halka açık şifresiz sistem durum özeti (servisler, 30 kontrol sparkline ve olaylar) |
| `GET /api/incidents` | Aktif ve geçmiş sistem olayları / duyurularını listeler |
| `POST /api/incidents` | Yeni olay veya planlı bakım duyurusu oluşturur |
| `PUT /api/incidents/{id}` | Olay detaylarını günceller |
| `POST /api/incidents/{id}/resolve` | Olayı çözüldü olarak işaretler |
| `DELETE /api/incidents/{id}` | Olay kaydını siler |
| `GET /api/uptime/{id}/daily-stats` | 365 günlük servis uptime özet istatistiklerini getirir |
| `GET /api/containers` | Konteyner listesi, durumları ve portları |
| `GET /api/containers/{id}/stats` | Anlık konteyner CPU%, RAM ve Net I/O verisi |
| `GET /api/containers/{id}/logs` | Son konteyner log satırları |
| `GET /api/containers/{id}/logs/stream` | Gerçek zamanlı SSE log akışı |
| `POST /api/containers/{id}/start` | Konteyneri başlatır |
| `POST /api/containers/{id}/stop` | Konteyneri durdurur |
| `POST /api/containers/{id}/pause` | Konteyneri duraklatır |
| `POST /api/containers/{id}/unpause` | Konteyneri devam ettirir |
| `POST /api/containers/{id}/restart` | Konteyneri yeniden başlatır |
| `GET /api/push-monitors` | Dead Man's Snitch monitörlerini listeler |
| `POST /api/push-monitors` | Yeni push monitörü oluşturur |
| `POST /api/push/{token}` | Cron ve yedekleme ping sinyali |
| `GET /api/backup/download` | Kilitlenmesiz SQLite dahili anlık yedek indirme (`.db`) |
| `GET /api/settings/db-stats` | Gerçek zamanlı SQLite ve WAL dosya boyutu telemetrisi |
| `GET /api/settings` | Tüm sistem ayarlarını getirir |
| `PUT /api/settings` | Sistem ayarlarını günceller |
| `GET /api/stream/events` | Server-Sent Events canlı durum akışı |
| `GET /api/auth/status` | Mevcut oturum ve Zero-Trust SSO tespiti |
| `GET /api/systems` | Kayıtlı uç sunucuları ve anlık CPU, RAM, Disk metriklerini listeler |
| `POST /api/systems` | Yeni bir uç sunucu kaydeder ve ajan token'ı üretir |
| `GET /api/systems/{id}/stream` | **SSE:** 100ms uyarlanabilir yüksek frekanslı canlı telemetri akışı |
| `GET /api/v1/agent/tunnel` | **WSS Tüneli:** Çift yönlü güvenli Corvus Uç Ajan bağlantısı |
| `GET /api/v1/systems/{id}/docker/inventory/{kind}` | Yönetici için salt okunur imaj, veri birimi veya ağ listesi |
| `GET /api/containers/{id}/resources` | Hedef konteynerin CPU, bellek, takas ve yeniden başlatma ayarlarını getirir |
| `PATCH /api/containers/{id}/resources` | Hedef konteynerin belirtilen kaynak ayarlarını değiştirir |
| `WS /api/containers/{id}/terminal?systemId={target}&shell=auto` | Yöneticiye seçili konteynerde kabuk açar |
| `GET /api/v1/systems/{id}/capabilities` | Seçilen hedefte erişilebilen araçları ve role uygun eylemleri gösterir |
| `GET /api/v1/compose/projects/inventory?systemId={id}` | Yöneticilere proje adını, konteyner sayısını ve dosya konumunun tanınıp tanınmadığını gösterir |
| `GET /api/v1/systems/{id}/systemd` | Servisleri ve güncel durumlarını listeler |
| `POST /api/v1/systems/{id}/systemd/{unitName}/action` | Servisi `{"action":"restart"}` gibi bir JSON gövdesiyle yönetir |
| `GET /api/v1/systems/{id}/systemd/{unitName}/logs` | Son `lines` kaydı getirir (varsayılan 100) |
| `GET /api/v1/systems/{id}/systemd/{unitName}/logs/live` | Günlük kayıtlarını ve devam imlecini getirir |
| `GET /api/compose/{projectName}/file` | YAML, varsa `.env` ve `revision` değerini getirir |
| `PUT /api/compose/{projectName}/file` | `expectedRevision` ile kaydeder ve yeni sürümü döndürür |
| `POST /api/compose/{projectName}/deploy` | `If-Match` ile belirtilen kayıtlı sürümü uygular |
| `GET /api/activity` | Yapılandırılmış denetim izi ve olay zaman tüneli |

### Mobil gezinme ve Panel görünümü

Telefonda alttaki dört kısayolu ve **Diğer** menüsünü kullanın. İşlem yapmadan önce etkin sistem adını kontrol edin. **Panel** görünümünü masaüstünde başlıktan, mobilde **Diğer** menüsünden seçin. Masaüstünde sayfalara sol kenar çubuğundan ulaşabilirsiniz. Aynı görünüm seçicisinden klasik düzene dönebilirsiniz. Tercihiniz bu tarayıcıda saklanır. Oturum açtıysanız masaüstünde başlıktaki çıkış simgesini, mobilde **Diğer → Çıkış Yap** seçeneğini kullanabilirsiniz.

Panel, seçili sistemin son bir saatlik CPU ve RAM geçmişini gösterir. Grafiğe dokunarak veya grafiğe odaklanıp yön tuşlarını kullanarak ölçümleri inceleyin. Docker ve servis listesinde sütun başlığına basarak sıralamayı değiştirin. Bir satırı açarak ayrıntıları görebilirsiniz.

### Seçilen sistemde erişim

Hub için `local-host`, uzak hedef için kayıtlı ajan kimliğini kullanın. Panel Docker envanterine, Compose aracına, systemd'ye ve günlüklere erişimi gösterir. Ajan çevrimdışıysa bağlantıyı kontrol edin. `upgrade_required` görürseniz ajanı güncelleyin. `unavailable` geçerli bir yanıt alınamadığını bildirir. Sunucunun çevrimiçi olması her araca erişilebildiği anlamına gelmez.

**Konteynerler → Compose grupları** görünümünde yöneticiler, mevcut projeleri taşımadan inceleyebilir. Envanterde hedef zorunludur. Dosya yolları, YAML ve ortam değişkenleri yanıta eklenmez. Konumun tanınması yazma iznini garanti etmez. Dosya erişimi, proje sahipliği ve sürüm denetimleri düzenleme sırasında uygulanır. Ajan, izin listesine eklenmeyen dış projeleri yalnızca listeler. İzleme profilinde Docker yazma işlemlerini vekil sunucu engeller. `CORVUS_DOCKER_READ_ONLY=true` Hub'ın panelde bildirdiği Docker eylemlerini sınırlar. Bu ayar tek başına API yazma işlemlerini engellemez.

### Docker envanteri, terminal ve kaynaklar

Konteynerler sayfasında Docker envanterini açın. `images`, `volumes` ve `networks` listelerinden yalnızca seçilen istenir. İmajın ilk etiketi veya kimliği, boyutu ve diğer türlerin sürücüsü gösterilir. Bu görünüm salt okunurdur. Sürücü ayarları, bağlantı yolları ve Docker etiketleri bu API'den dönmez. Sınır tür başına 1024 kayıt ve 8 MiB Docker yanıtıdır.

Uzak terminal ve kaynak yönetimi için Hub kimlik doğrulamasını açın, yönetici olarak oturum açın ve ajanı güncelleyin. İsteklerde 64 karakterli tam konteyner kimliğini ve açık hedefi kullanın. Kaynak isteklerinde `X-System-Id` veya `systemId` geçerlidir. Örneğin `{"cpuCores":0.5}` yalnız CPU sınırını değiştirir. Mevcut RAM ve takas toplamı 0 ise veya yeni RAM sınırı bu toplamı aşıyorsa ikisini birlikte belirtin. Örneğin `{"memoryMb":64,"memorySwapMb":128}` ile 64 MiB RAM ve en fazla 64 MiB ek takas alanı tanımlanır. Mevcut toplam -1 ise takas sınırsızdır. Docker değişikliği doğrulanamazsa yeniden denemeden önce geçerli değerleri okuyun.

Uzak terminal varsayılan olarak kapalıdır. Yalnız güvendiğiniz ajanlarda `CORVUS_ALLOW_TERMINAL=true` kullanın. Ters vekil, özgün `Host` başlığını korumalı ve HTTPS için güvenilir vekil üzerinden `X-Forwarded-Proto` iletmelidir. Tarayıcı aynı kökenden bağlanır. Ajan bağlantısı başına bir terminal, ileti başına 64 KiB ve oturum başına 30 dakika sınırı vardır. Hedef değişimi veya sekmenin gizlenmesi uzak bağlantıyı kapatır. İşlemi bitirmek için bağlantıyı kesmeden önce kabuktan çıkın. Bağlantının kapanması konteynerdeki her sürecin sonlandığını garanti etmez.

### systemd ve günlük erişimi

Hub için `local`, uzak sistem için kayıtlı ajan kimliğini kullanın. Birim adını `nginx.service` gibi tam yazın. Kimlik doğrulaması açıkken oturum açan kullanıcılar servisleri listeleyebilir. Günlükleri okuma, Compose projelerini düzenleme ve `start`, `stop`, `restart`, `enable`, `disable` işlemleri yönetici yetkisi gerektirir.

İlk isteği imleç olmadan `/api/v1/systems/{id}/systemd/{unitName}/logs/live?lines=100` yoluna gönderin. Dönen `cursor` değerini URL için kodlayıp sonraki isteğe sorgu parametresi olarak ekleyin. **Canlı izle** her yanıttan sonra iki saniye bekler ve tekrarlanan kayıtları korur. HTTP 410 önceki kaydın eşleştirilemediğini bildirir. İzlemeyi imleç olmadan yeniden başlatın. Eski ajan 501 döndürürse `/logs` ile son kayıtları okuyup elle yenileyin.

### Uzak Compose

Her istekte `X-System-Id` başlığına veya `systemId` sorgu parametresine ajan kimliğini ya da yerel hedef için `local-host` yazın. Boş veya çelişkili hedefler 400 döndürür. Eski dosya ve dağıtım uç noktalarında ikisi de yoksa yerel Hub seçilir. Başarısız uzak istek yerel Hub'a yönlendirilmez. Hem `/api/compose` hem `/api/v1/compose` kullanılabilir.

Linux ajanı varsayılan olarak kendi çalıştırılabilir dosyasının yanındaki mevcut `stacks/<project>/compose.yaml` projelerini ve varsa `.env` dosyalarını yönetir. Dışarıdaki bir projeyi taşımadan düzenlemek için hedef ajan üzerinde açıkça izin verin. Aşağıdaki örneği yalnızca proje dizinine tam erişim vermek istiyorsanız ajan hizmetine ekleyin.

```yaml
environment:
  CORVUS_COMPOSE_PROJECTS: '[{"name":"lab","directory":"/srv/lab","files":["compose.yaml","override.yaml"]}]'
volumes:
  - /srv/lab:/srv/lab
```

Yönetici oturumu zorunludur. İzin, ilk YAML dosyasını ve aynı dizindeki `.env` dosyasını okumayı, oluşturulabilen `.env` dahil değişiklikleri kaydetmeyi ve tüm YAML dosyalarını sırayla uygulamayı kapsar. Tüm dosyalar sürüm denetimine katılır. Docker etiketleri proje adını, çalışma dizinini ve dosya sırasını doğrulamalıdır. En az bir konteyner gerekir. İzin listesinde aynı proje adı veya dizin iki kez kullanılamaz. Hatalı liste yapılandırmayı kapatır.

Yalnız güvendiğiniz, başka kullanıcıların değiştiremediği dizinleri kullanın. Sembolik bağlar, çoklu sabit bağlar, özel dosyalar ve farklı ortam dosyaları reddedilir. Çalışma dizini, YAML içindeki ek başvuruları veya Docker yetkilerini sınırlayan bir güvenlik alanı değildir. Docker ile proje uygulayan yöneticilere makine yönetimi düzeyinde güven gerekir. Aynı projeye tek bir yönetici süreçten yazın. Ayarı yerel Hub'da kullanırsanız yalnızca izin listesindeki projeleri düzenleyebilirsiniz. Hub'da bu ayar yoksa mevcut yerel yol çözümlemesi devam eder.

`expectedRevision` için seçilen düğümden okunan sürümü, `If-Match` için kayıttan dönen yeni sürümü kullanın. 409, sürümün uyuşmadığını veya ajanın projeyi doğrulayamadığını bildirir. Hedefi, proje etiketlerini ve dosyaları kontrol edip yeniden yükleyin. 501, ajanın bu Compose işlemini desteklemediğini bildirir. Düzenlemeden önce ajanı güncelleyin. Çevrimdışı ajan 503 döndürür.

**Çalışma ortamı.** Varsayılan imajlarda gerekli komut satırı araçları ve ana makineye erişim hazır olmayabilir. Seçilen sistemde servis yönetimi için `systemctl` ve sistem veri yoluna erişim, günlükler için `journalctl` ve günlük okuma izni gerekir. Compose uygulamak için Docker erişimi, Compose eklentili Docker CLI ve yazılabilir proje dosyaları gerekir.

---

## 🛠️ Kaynak Koddan Geliştirme ve Derleme

### Gereksinimler
- [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Node.js 20+](https://nodejs.org/)

### Projeyi Derleme
1. **Frontend:**
   ```bash
   cd src/Corvus.Web
   npm install
   npm run build
   ```
2. **Backend:**
   ```bash
   cd ../Corvus.Api
   dotnet run
   ```

   Windows’ta Docker Desktop Linux kapsayıcı modundayken backend’i veya Docker gerektiren testleri çalıştırmadan önce PowerShell’de `$env:DOCKER_HOST = 'npipe:////./pipe/dockerDesktopLinuxEngine'` ayarını yapın.

3. **Otomatik Testleri Çalıştırma:**
   ```bash
   # Backend Testleri
   dotnet test tests/Corvus.Api.Tests

   # Frontend Testleri
   cd src/Corvus.Web && npm test
   ```

---

### GitHub Actions üzerinden yayın

GitHub Actions Secrets içinde `DEPLOY_URL`, `DEPLOY_TOKEN`, `DEPLOY_PAYLOAD`, `CORVUS_READY_URL` ve `CORVUS_READY_TOKEN` tanımlayın. HTTPS doğrulama servisi ayrı bir salt okunur Bearer anahtarıyla Hub’ın `/api/ready` çıktısını düz metin olarak döndürmelidir. Yükseltmeden önce tutarlı bir SQLite yedeği alın ve çalışan imajların digest değerlerini kaydedin. Dağıtım servisi Hub’ı `latest` üzerinden çektiği için bu etiket canlı denetimden önce değişir. Ajan etiketi yalnızca Hub beklenen derleme kimliğini döndürdüğünde değişir.

Dağıtım betiği çağrılmadan önce hata oluşursa iş akışı, Hub `latest` etiketi hâlâ bu çalıştırmanın digest değerini gösteriyorsa etiketi geri almayı dener. Çağrıdan sonra SQLite şeması değişmiş olabileceği için zaman aşımı, ret veya ajan hatasında Hub etiketi korunur. Yarım kalan ajan etiketi güncellemesi yalnızca aynı digest koşuluyla geri alınır. İş akışı SQLite şemasını otomatik olarak eski sürüme döndürmez.

Yeniden denemeden önce Actions adım özetindeki önceki digest değerlerini çalışan imajlarla karşılaştırın. Dağıtım durumunu, `/api/ready` yanıtını ve SQLite şemasını kontrol edin. Geri dönüş gerekiyorsa yazma işlemlerini durdurun, mevcut veritabanını saklayın ve eski Hub’ı başlatmadan önce doğrulanmış uyumlu bir yedeği geri yükleyin.

## 💡 İlham Kaynakları & Teşekkürler (Inspirations & Credits)

Corvus, açık kaynak homelab, konteyner yönetimi ve sistem izleme ekosistemindeki öncü araçların felsefelerinden ilham alarak .NET 10 Native AOT üzerinde tek ve ultra hafif bir komuta merkezi olarak tasarlanmıştır:
- [Uptime Kuma](https://github.com/louislam/uptime-kuma) — İzleme mantığı ve durum sayfası felsefesi
- [Beszel](https://github.com/henrygd/beszel) — Hafif telemetri ve sistem kaynak takibi yaklaşımı
- [Portainer](https://github.com/portainer/portainer) — Konteyner yaşam döngüsü vizyonu
- [Coolify](https://github.com/coollabsio/coolify) — Dağıtım motoru ve geliştirici deneyimi ergonomisi
- [Watchtower](https://github.com/containrrr/watchtower) — Otomatik konteyner güncelleme ve imaj yoklama kavramları
- [Checkmate](https://github.com/bluewave-labs/checkmate) — Olay (incident) yönetimi ve modern gözlemlenebilirlik estetiği

---

## 📄 Lisans

Bu proje [MIT Lisansı](LICENSE) altında lisanslanmıştır.
