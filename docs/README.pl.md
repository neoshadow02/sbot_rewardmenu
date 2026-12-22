# 🎛️ Kontroler Menu Nagród Streamer.bot (`sbot_rewardmenu`)

🌐 **Języki:** [🇩🇪 Deutsch](README.de.md) · [🇺🇸 English](README.en.md) · [🇪🇸 Español](README.es.md) · [🇫🇷 Français](README.fr.md) · [🇧🇷 Português (BR)](README.pt-br.md) · [🇹🇷 Türkçe](README.tr.md) · [🇳🇱 Nederlands](README.nl.md) · **🇵🇱 Polski**

Uniwersalny **kontroler menu nagród punktów kanału Twitch** dla **Streamer.bot v1.0.7+** z **wielojęzycznym interfejsem WPF Dark-Mode (8 języków + `custom` + wykrywanie OS)**, nieograniczonymi zagnieżdżonymi podmenu, sortowaniem i interaktywnym symulatorem na żywo.

## ✨ Najważniejsze funkcje
- **🖥️ Wielojęzyczne GUI WPF (6 zakładek):** Uruchamia się w języku systemu Windows (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl`; domyślnie `en`), a w trybie `custom` używa języka angielskiego.
- **📂 Nieograniczone podmenu i Auto-Router:** Grupuj nagrody w podmenu z przyciskiem Wstecz i opcjonalnym zwrotem punktów.
- **🎮 Interaktywny symulator menu:** Testuj bezpiecznie na sucho lub na żywo na Twitchu, sortuj i zmieniaj nazwy bez utraty ID nagród.
- **💾 Zapis JSON i Dwukanałowy Auto-Updater:** Atomowy zapis w `plugins\sbot_rewardmenu\data\settings.json` i przywracanie.

## 🚀 Instalacja i aktualizacja
1. Skopiuj [`import.sb`](../import.sb) → **Streamer.bot** → **Import** → **Ctrl+V** → **Import**.
2. Otwórz **`[Reward Menu] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. Dodaj wyzwalacz **Twitch → Channel Reward → Reward Redemption** w **`[Reward Menu] - Auto-Router (All Rewards)`**.
4. Otwórz **`[Reward Menu] - Settings GUI - Open GUI`** → prawy klik → **Test Trigger** → zapisz.
5. Do aktualizacji użyj [`update.sb`](../update.sb) z opcją **Overwrite Existing**.

## 📄 Licencja
Zobacz [LICENSE](../LICENSE).
