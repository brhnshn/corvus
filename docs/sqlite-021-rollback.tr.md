# SQLite 021 geri dönüş provası

021, sistem ve saat başına tek satır zorunluluğu getirir. 1.6.26 Hub aynı saatin
10.01 ve 10.31 örneklerini ayrı çalışmalarda toplulaştırınca ikinci INSERT
uq_metric_hour ile çakışır. **Eski Hub imajını yükseltilmiş veri dizini ile başlatmayın.**
İndeksleri kaldırmak birleştirilmiş satırları ve önceki şemayı geri getirmez.

## Yükseltmeden önce

1. Her Hub ve Agent için çalışan imaj kimliğini ve değişmez depo özetini kaydedin.
   Her makinede konteyner adını uyarlayarak aşağıdaki komutları çalıştırın.
   Özet yoksa yerel imajı kimliğiyle arşivleyin. Önceki Compose dosyasını,
   ayarları ve sırları güvenli ortamda saklayın. latest etiketine güvenmeyin.

   ~~~sh
   id=$(docker inspect --format '{{.Image}}' corvus)
   docker image inspect --format '{{.Id}} {{json .RepoDigests}}' "$id"
   ~~~

2. Yazıları durdurun. Agent'ları ve Hub'ı durdurup eski veri birimini koruyun.
   SQLite .backup ile ayrı diske bağımsız bir kopya alın. Örnekte /data mevcut
   birimin bağlı olduğu dizindir. Hedef boş, erişimi kısıtlı bir dizin olmalıdır.

   ~~~sh
   set -eu
   umask 077
   recovery=$(mktemp -d /secure/corvus-XXXXXXXX)
   sqlite3 -readonly /data/corvus.db ".backup '$recovery/corvus.db'"
   test "$(sqlite3 -readonly "$recovery/corvus.db" 'PRAGMA integrity_check;')" = ok
   sqlite3 -readonly "$recovery/corvus.db" 'SELECT ScriptName FROM SchemaVersions ORDER BY ScriptName;'
   sha256sum "$recovery/corvus.db" > "$recovery/SHA256SUMS"
   ~~~

3. Kopyada son geçişin eski Hub sürümüyle uyumunu doğrulayın. İzole ortamda
   önce eski Hub ve Agent ile açın. Ayrı bir kopyada yeni Hub ve eski Agent,
   ardından yeni Agent ile bağlantı, metrik alımı ve toplulaştırmayı kontrol edin.
   Gerçek Docker soketini, dış bildirimleri ve üretim ağını provaya bağlamayın.
   Testler geçene kadar canlı yükseltmeyi erteleyin.

## Hub'ın otomatik koruması

021 bekliyorsa Hub mevcut veritabanını ilk bekleyen betikten önce SQLite
Backup API ile WAL dahil kopyalar. Boş kurulumda bu adım atlanır.
Varsayılan konum /data/corvus.db.pre-021/&lt;UTC-kimlik&gt;/snapshot.db.
Tam bir kopya ve geçiş için yeterli disk alanı bırakın. Hub bütünlük kontrolü
ve kapatma tamamlanınca dosyayı bu adla yayımlar. Hata başlangıcı durdurur.
.partial dosyasını kullanmayın. Her deneme ayrı dizine yazılır. İlk yükseltmenin
zamanını ve günlüğündeki yolu saklayın. Daha sonraki denemede şema ilerlemiş olabilir.

Bu kopya aynı disktedir ve kullanıcı hesapları, oturumlar, anahtarlar içerebilir.
Dizine yalnız işletmecinin erişmesini sağlayın. Yönetilen yedek rotasyonu bu
kopyaları temizlemez. 021 zaten uygulandıysa geçmiş yedek kendiliğinden oluşmaz.

## Geri dönüş

1. Yazıları durdurun. Yeni veri birimini koruyun. Yedek sonrasındaki olay ve
   değişiklikler eski kopyada bulunmaz. Kaybı değerlendirin, gerekiyorsa
   verileri ayrıca uzlaştırın. Doğrulanmış eski kopya yoksa dönüşü durdurun.
2. Yukarıdaki harici yedeği sha256sum -c ile kontrol edin veya ilk geçiş
   öncesi snapshot.db dosyasını seçin. **Yeni, boş bir birime** corvus.db
   adıyla kopyalayın. Eski WAL, SHM veya restore işaretçisini taşımayın.
   Bütünlük ve SchemaVersions sorgularını bu birimde tekrarlayın.
3. Önceki ayarlar ve sabitlenmiş imajlarla yalnız bu birimi kullanan eski Hub'ı
   başlatın. Erişimi açmadan önce kullanıcı izinlerini, oturumları ve iptal
   edilmiş belirteçleri kontrol edin. Eski Agent'ları bağlayın. Giriş,
   servis listesi, metrik akışı ve aynı saate ikinci toplulaştırmayı doğrulayın.
   Kaynak birimleri ve yedekleri doğrulama bitene kadar ayrı tutun.

## Yerel sınama

~~~sh
dotnet test tests/Corvus.Api.Tests --filter FullyQualifiedName~MigrationRollbackTests
~~~

Test geçici 016 veritabanında WAL açıkken gerçek geçişleri çalıştırır.
Eski SQL ile çakışmayı ve ayrı dizinde geri dönüşü doğrular. İmajlarla
karma sürüm provası ayrıca yapılmalıdır.
