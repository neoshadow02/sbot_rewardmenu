# 🎛️ Streamer.bot Ödül Menü Kontrolcüsü (`sbot_rewardmenu`)

🌐 **Diller:** [🇩🇪 Deutsch](README.de.md) · [🇺🇸 English](README.en.md) · [🇪🇸 Español](README.es.md) · [🇫🇷 Français](README.fr.md) · [🇧🇷 Português (BR)](README.pt-br.md) · **🇹🇷 Türkçe** · [🇳🇱 Nederlands](README.nl.md) · [🇵🇱 Polski](README.pl.md)

**Çok dilli Karanlık Mod WPF Ayar Arayüzü (8 dil + `custom` + otomatik OS algılama)**, sınırsız iç içe alt menüler, menü bazlı sıralama ve etkileşimli Canlı Menü Simülatörü sunan **Streamer.bot v1.0.7+ Twitch Kanal Puanı Ödül Menü Kontrolcüsü**.

## ✨ Özellikler
- **🖥️ Çok Dilli WPF Arayüzü (6 Sekme):** Windows dilinde otomatik açılır (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl`; varsayılan `en`) ve `custom` modunda arayüz İngilizce kalır.
- **📂 Sınırsız Alt Menüler ve Tek Tetikleyicili Auto-Router:** Ödülleri alt menülere ayırın, Geri düğmesi ve otomatik iade ekleyin.
- **🎮 Etkileşimli Menü Simülatörü:** Güvenli deneme veya Twitch'te canlı geçiş yapın, ID'leri koruyarak yeniden adlandırın.
- **💾 JSON Kalıcılığı ve Çift Kanallı Güncelleyici:** `plugins\sbot_rewardmenu\data\settings.json` altında atomik kayıt ve geri alma.

## 🚀 Kurulum ve Güncelleme
1. [`import.sb`](../import.sb) dosyasını kopyalayın → **Streamer.bot** → **Import** → **Ctrl+V** → **Import**.
2. **`[Reward Menu] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. **`[Reward Menu] - Auto-Router (All Rewards)`** eylemine **Twitch → Channel Reward → Reward Redemption** tetikleyicisini ekleyin.
4. **`[Reward Menu] - Settings GUI - Open GUI`** → sağ tık → **Test Trigger** → ayarları kaydedin.
5. Güncellemeler için [`update.sb`](../update.sb) dosyasını **Overwrite Existing** ile içe aktarın.

## 📄 Lisans
Bkz. [LICENSE](../LICENSE).
