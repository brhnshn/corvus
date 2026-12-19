<div align="center">

[![English](https://img.shields.io/badge/Language-English-blue?style=for-the-badge)](design-system.md)
[![Türkçe](https://img.shields.io/badge/Dil-T%C3%BCrk%C3%A7e-red?style=for-the-badge)](design-system.tr.md)

</div>

# Kuzgun · Corvus tasarım sistemi

Panel, giriş, herkese açık durum sayfası ve diyalog pencereleri tek koyu tema kullanır. İki genel bakış düzeni de aynı temayı paylaşır. Ekranlar yalıtılmış örnek verilerle oluşturuldu.

![Kuzgun](screenshots/dashboard-tr.png)

## Ortak bileşenler

| Kaynak | Sorumluluk |
|---|---|
| [tokens.css](../src/Corvus.Web/src/kuzgun/tokens.css) | Zemin #08080b, kart #111116, metin #ededf2, birincil eylem #cbd2da. |
| [shell.css](../src/Corvus.Web/src/kuzgun/shell.css) | Kaydırılabilir menü, 40 piksel satır ve aynı yükseklikte seçim zemini. |
| [controls.css](../src/Corvus.Web/src/kuzgun/controls.css) | Butonlar, form alanları, seçimler, devre dışı durum ve klavye odağı. |
| [overview.css](../src/Corvus.Web/src/kuzgun/overview.css) | Kaynak kartları, saatlik grafik ve duyarlı envanter. CPU bulut grisi, RAM turkuaz. |

[Ortak bileşenleri](../src/Corvus.Web/src/components/ui) kullanın. İstekleri [API katmanında](../src/Corvus.Web/src/api) tutun. Durumu renkle birlikte yazıyla gösterin. Klavye odağını, azaltılmış hareketi ve iki dildeki metinleri 390 piksel genişlikte ve kısa masaüstü ekranında kontrol edin. Eksik ölçümü sıfır göstermeyin.

<img alt="Kuzgun mobile" width="320" src="screenshots/mobile-tr.png" />

## 5. Logo

- **Ana logo (master):** Tek renk (monochrome), kuzgun kafası silüeti — icon-only tasarım
- **Wordmark:** "Corvus" tipografisi ikonun yanında responsive olarak konumlandırılır
