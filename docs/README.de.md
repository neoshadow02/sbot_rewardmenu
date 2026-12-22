# 🎛️ Streamer.bot Reward Menu Controller (`sbot_rewardmenu`)

🌐 **Sprachen:** **🇩🇪 Deutsch** · [🇺🇸 English](README.en.md) · [🇪🇸 Español](README.es.md) · [🇫🇷 Français](README.fr.md) · [🇧🇷 Português (BR)](README.pt-br.md) · [🇹🇷 Türkçe](README.tr.md) · [🇳🇱 Nederlands](README.nl.md) · [🇵🇱 Polski](README.pl.md)

Universeller **Twitch Channel Point Reward Menu Controller** für **Streamer.bot v1.0.7+** mit nativer **mehrsprachiger Dark-Mode WPF Settings-GUI (8 Sprachen + `custom` + OS-Auto-Erkennung)**, unbegrenzt verschachtelbaren Submenüs, Per-Menü-Sortierung, ID-erhaltendem Umbenennen und interaktivem Live-Menü-Simulator.

## ✨ Highlights
- **🖥️ Mehrsprachige WPF Settings-GUI (6 Tabs):** Startet automatisch in deiner Windows-Anzeigesprache (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl`; Fallback `en`) und nutzt im `custom`-Modus Englisch als GUI-Basis bei eigenen Chat-Texten.
- **📂 Unbegrenzte Submenüs & 1-Trigger Auto-Router:** Gruppiere beliebig viele Kanalpunkte-Rewards in verschachtelbare Menüs mit optionalem Zurück-Button und Auto-Refund.
- **🎮 Interaktiver Menü-Simulator:** Teste Menüs im sicheren Trockenlauf oder schalte live auf Twitch, sortiere Rewards und benenne sie ID-erhaltend um.
- **💾 JSON-Persistenz & Dual-Channel Auto-Updater:** Atomares Speichern unter `plugins\sbot_rewardmenu\data\settings.json`, Backup-Rotation, `!rmUpdate` / `!rmGetUpdate` & Rollback.

## 🚀 Installation & Update
1. [`import.sb`](../import.sb) kopieren → **Streamer.bot** → **Import** → **Strg+V** → **Import**.
2. **`[Reward Menu] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. In **`[Reward Menu] - Auto-Router (All Rewards)`** den Trigger **Twitch → Channel Reward → Reward Redemption** hinzufügen.
4. **`[Reward Menu] - Settings GUI - Open GUI`** → Rechtsklick → **Test Trigger** → konfigurieren & speichern.
5. Für Updates [`update.sb`](../update.sb) mit **Overwrite Existing** verwenden.

## 📄 Lizenz
Siehe [LICENSE](../LICENSE).
