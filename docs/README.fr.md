# 🎛️ Contrôleur de Menu Récompenses (`sbot_rewardmenu`)

🌐 **Langues :** [🇩🇪 Deutsch](README.de.md) · [🇺🇸 English](README.en.md) · [🇪🇸 Español](README.es.md) · **🇫🇷 Français** · [🇧🇷 Português (BR)](README.pt-br.md) · [🇹🇷 Türkçe](README.tr.md) · [🇳🇱 Nederlands](README.nl.md) · [🇵🇱 Polski](README.pl.md)

**Contrôleur universel de menus de Points de Chaîne Twitch** pour **Streamer.bot v1.0.7+** avec **interface WPF sombre multilingue (8 langues + `custom` + détection OS)**, sous-menus imbriqués illimités, tri par menu et simulateur interactif en direct.

## ✨ Points forts
- **🖥️ Interface WPF multilingue (6 onglets) :** S'ouvre dans la langue de Windows (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl` ; défaut `en`) et utilise l'anglais en mode `custom`.
- **📂 Sous-menus illimités & Auto-Router :** Organisez vos récompenses en sous-menus avec bouton Retour et remboursement automatique optionnel.
- **🎮 Simulateur interactif :** Testez en simulation sûre ou en direct sur Twitch, triez et renommez sans changer les IDs.
- **💾 Persistance JSON & Auto-Updater Dual-Channel :** Sauvegarde atomique dans `plugins\sbot_rewardmenu\data\settings.json` et retour arrière.

## 🚀 Installation & mise à jour
1. Copiez [`import.sb`](../import.sb) → **Streamer.bot** → **Import** → **Ctrl+V** → **Import**.
2. Ouvrez **`[Reward Menu] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. Ajoutez le déclencheur **Twitch → Channel Reward → Reward Redemption** sur **`[Reward Menu] - Auto-Router (All Rewards)`**.
4. Ouvrez **`[Reward Menu] - Settings GUI - Open GUI`** → clic droit → **Test Trigger** → enregistrez.
5. Pour mettre à jour, utilisez [`update.sb`](../update.sb) avec **Overwrite Existing**.

## 📄 Licence
Voir [LICENSE](../LICENSE).
