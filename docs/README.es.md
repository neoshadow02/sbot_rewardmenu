# 🎛️ Controlador de Menú de Recompensas (`sbot_rewardmenu`)

🌐 **Idiomas:** [🇩🇪 Deutsch](README.de.md) · [🇺🇸 English](README.en.md) · **🇪🇸 Español** · [🇫🇷 Français](README.fr.md) · [🇧🇷 Português (BR)](README.pt-br.md) · [🇹🇷 Türkçe](README.tr.md) · [🇳🇱 Nederlands](README.nl.md) · [🇵🇱 Polski](README.pl.md)

**Controlador universal de menús de Puntos de Canal de Twitch** para **Streamer.bot v1.0.7+** con **GUI WPF en modo oscuro multilingüe (8 idiomas + `custom` + detección del SO)**, submenús anidados ilimitados, ordenación por menú y simulador interactivo en vivo.

## ✨ Características
- **🖥️ GUI WPF multilingüe (6 pestañas):** Se abre en el idioma de Windows (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl`; respaldo `en`) y usa inglés como base en modo `custom`.
- **📂 Submenús ilimitados y Auto-Router:** Agrupa recompensas en submenús anidados con botón Atrás y reembolso automático opcional.
- **🎮 Simulador interactivo:** Prueba en modo seguro o en vivo en Twitch, ordena recompensas y renombra manteniendo el ID.
- **💾 Persistencia JSON y Auto-Updater Dual-Channel:** Guardado atómico en `plugins\sbot_rewardmenu\data\settings.json`, copias automáticas y reversión.

## 🚀 Instalación y actualización
1. Copia [`import.sb`](../import.sb) → **Streamer.bot** → **Import** → **Ctrl+V** → **Import**.
2. Abre **`[Reward Menu] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. Añade el trigger **Twitch → Channel Reward → Reward Redemption** en **`[Reward Menu] - Auto-Router (All Rewards)`**.
4. Abre **`[Reward Menu] - Settings GUI - Open GUI`** → clic derecho → **Test Trigger** → guarda.
5. Para actualizar, usa [`update.sb`](../update.sb) con **Overwrite Existing**.

## 📄 Licencia
Ver [LICENSE](../LICENSE).
