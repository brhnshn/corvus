# Corvus 24 saat kaynak ölçümü

Linux üzerinde Bash, Python 3, util-linux, iproute2 ve root yetkisiyle ağ ve mount ad alanı açabilen bir `sudo` gerekir. Denenecek Hub ve Agent ikililerini önceden hazırlayın. DLL kullanıyorsanız uygun `dotnet` komutunu PATH'e ekleyin. Araç bağımlılık indirmez ve kalıcı servis açmaz.

```bash
./perf-run.sh ./results /mutlak/yol/Corvus.Api /mutlak/yol/Corvus.Agent
```

Varsayılan ölçüm 86.400 saniye, örnekleme aralığı 60 saniyedir. Son iki argüman süreyi 1–86.400 saniye ve aralığı 1–600 saniye arasında değiştirir. Yerel kurulum doğrulaması için örnek değerler `10 2`. Ön plandaki test Ctrl+C ile durdurulabilir. Ayrı kabuktan durdurmak için koşunun yazdırdığı dizin altında `touch results/perf.XXXXXX/stop` çalıştırın. Örneklenen satırlar ölçüm boyunca CSV'ye yazılır. Normal ya da kontrollü duruşta JSON özet üretilir.

Her koşu `results/perf.*` altında yeni kullanıcı oturumu, Agent ve SQLite durumu oluşturur. Ölçüm başladığında ve her beş dakikada bir Agent çevrimiçi olmalı ve son telemetri en çok 120 saniye önce toplanmış olmalı. Gerekirse yönetici oturumu yenilenir. Başarılı kontroller `logs/health.jsonl` dosyasına yazılır. Hub ve Agent yalnız test kullanıcısının eriştiği ad alanında çalışır. Ağda sadece loopback açıktır. `/run`, Docker ve containerd veri kökleri maskelenir. İki süreç de ayrı bir test durum dizini ve bulunmayan Docker soketi kullanır. Docker motoru ve registry gerekmez.

`logs/samples.csv` süreç RSS'ini, kümülatif kullanıcı+sistem CPU saniyesini, aralıktaki tek çekirdek CPU yüzdesini ve sentetik durumun ayrılmış disk baytlarını içerir. `logs/summary.json` örneklenen tepe RSS ve CPU değerleri, toplam CPU süresi, ölçüm süresi ve başlangıç/bitiş disk boyutunu verir. `logs/hub.log` ve `logs/agent.log` her süreç için en fazla 32 KiB son çıktı taşır. Ölçüm varsayılan aralıkla 24 saatte iki süreç için yaklaşık 2.900 veri satırı yazar.

Bu koşu bir Hub ve bir Agent arasındaki yerel Linux telemetrisi ve veritabanı iş yükünü ölçer. Docker iş yükü ölçümü için ayrıca atılabilir, ayrı Docker motorları ve temsili sentetik konteyner yükü gerekir. Agent, makinenin çekirdek tarafından sunulan gerçek CPU, RAM ve disk telemetrisini toplar. Kayıtlar, erişim oturumu, veritabanı ve trafik sentetiktir. Ölçüm CSV’sindeki CPU ve RSS ise yalnız bu testte başlatılan Hub ve Agent süreçlerine aittir. Disk sütunu test durumunun tamamına aittir ve aynı örnekleme anındaki iki satırda aynı değer bulunur.

## Web paketi

Vite derlemesi tamamlandıktan sonra depo kökünden `python3 -B tests/Performance/web-assets.py src/Corvus.Api/wwwroot` çalıştırın. Araç HTML'de belirtilen JavaScript ve CSS dosyalarının toplamını ve tüm paketlerin toplamını ayrı verir. Her dosya gzip ile ayrı sıkıştırılır. İsteğe bağlı `--max-preloaded-gzip` parametresi bayt cinsinden sınır koyar. Hesaba sayfa açıldıktan sonra yapılan dinamik istekler, resimler ve HTTP başlıkları dahil edilmez.
