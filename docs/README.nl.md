# 🎛️ Streamer.bot Reward Menu Controller (`sbot_rewardmenu`)

🌐 **Talen:** [🇩🇪 Deutsch](README.de.md) · [🇺🇸 English](README.en.md) · [🇪🇸 Español](README.es.md) · [🇫🇷 Français](README.fr.md) · [🇧🇷 Português (BR)](README.pt-br.md) · [🇹🇷 Türkçe](README.tr.md) · **🇳🇱 Nederlands** · [🇵🇱 Polski](README.pl.md)

Universele **Twitch Channel Point Reward Menu Controller** voor **Streamer.bot v1.0.7+** met **meertalige Dark-Mode WPF Settings-GUI (8 talen + `custom` + OS-detectie)**, onbeperkte geneste submenu's, sortering per menu en een interactieve Live Menu Simulator.

## ✨ Hoogtepunten
- **🖥️ Meertalige WPF Settings-GUI (6 tabbladen):** Opent automatisch in je Windows-taal (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl`; fallback `en`) en gebruikt Engels in `custom`-modus.
- **📂 Onbeperkte submenu's & 1-Trigger Auto-Router:** Groepeer rewards in submenu's met optionele Terug-knop en auto-refund.
- **🎮 Interactieve Menu Simulator:** Test veilig in proefdraai of schakel live op Twitch, sorteer en hernoem met behoud van Reward-ID's.
- **💾 JSON-opslag & Dual-Channel Auto-Updater:** Atomair opslaan in `plugins\sbot_rewardmenu\data\settings.json` en rollback.

## 🚀 Installatie & Update
1. Kopieer [`import.sb`](../import.sb) → **Streamer.bot** → **Import** → **Ctrl+V** → **Import**.
2. Open **`[Reward Menu] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. Koppel trigger **Twitch → Channel Reward → Reward Redemption** aan **`[Reward Menu] - Auto-Router (All Rewards)`**.
4. Open **`[Reward Menu] - Settings GUI - Open GUI`** → rechtermuisklik → **Test Trigger** → opslaan.
5. Gebruik voor updates [`update.sb`](../update.sb) met **Overwrite Existing**.

## 📄 Licentie
Zie [LICENSE](../LICENSE).
