# 🎛️ Streamer.bot Reward Menu Controller (`sbot_rewardmenu`)

🌐 **Languages:** [🇩🇪 Deutsch](README.de.md) · **🇺🇸 English** · [🇪🇸 Español](README.es.md) · [🇫🇷 Français](README.fr.md) · [🇧🇷 Português (BR)](README.pt-br.md) · [🇹🇷 Türkçe](README.tr.md) · [🇳🇱 Nederlands](README.nl.md) · [🇵🇱 Polski](README.pl.md)

Universal **Twitch Channel Point Reward Menu Controller** for **Streamer.bot v1.0.7+** with a native **multilingual Dark-Mode WPF Settings GUI (8 languages + `custom` + OS auto-detection)**, unlimited nested submenus, per-menu sorting, ID-preserving renaming, and an interactive Live Menu Simulator.

## ✨ Highlights
- **🖥️ Multilingual WPF Settings GUI (6 Tabs):** Automatically opens in your Windows display language (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl`; fallback `en`) and uses English as GUI base in `custom` mode.
- **📂 Unlimited Submenus & 1-Trigger Auto-Router:** Group Twitch Channel Point rewards into nested submenus with optional Back button and auto-refund.
- **🎮 Interactive Menu Simulator:** Test safely in Dry Run or toggle Live on Twitch, sort rewards, and rename without changing Twitch Reward IDs.
- **💾 JSON Persistence & Dual-Channel Auto-Updater:** Atomic saves under `plugins\sbot_rewardmenu\data\settings.json`, backup rotation, `!rmUpdate` / `!rmGetUpdate` & rollback.

## 🚀 Installation & Update
1. Copy [`import.sb`](../import.sb) → **Streamer.bot** → **Import** → **Ctrl+V** → **Import**.
2. Open **`[Reward Menu] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. Attach trigger **Twitch → Channel Reward → Reward Redemption** to **`[Reward Menu] - Auto-Router (All Rewards)`**.
4. Open **`[Reward Menu] - Settings GUI - Open GUI`** → right-click → **Test Trigger** → configure & save.
5. For updates, use [`update.sb`](../update.sb) with **Overwrite Existing**.

## 📄 License
See [LICENSE](../LICENSE).
