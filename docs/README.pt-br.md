# 🎛️ Controlador de Menu de Recompensas (`sbot_rewardmenu`)

🌐 **Idiomas:** [🇩🇪 Deutsch](README.de.md) · [🇺🇸 English](README.en.md) · [🇪🇸 Español](README.es.md) · [🇫🇷 Français](README.fr.md) · **🇧🇷 Português (BR)** · [🇹🇷 Türkçe](README.tr.md) · [🇳🇱 Nederlands](README.nl.md) · [🇵🇱 Polski](README.pl.md)

**Controlador universal de menus de Pontos do Canal da Twitch** para **Streamer.bot v1.0.7+** com **GUI WPF Dark-Mode multilíngue (8 idiomas + `custom` + detecção do SO)**, submenus aninhados ilimitados, ordenação por menu e simulador interativo ao vivo.

## ✨ Destaques
- **🖥️ GUI WPF multilíngue (6 abas):** Abre no idioma do Windows (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl`; padrão `en`) e usa inglês como base no modo `custom`.
- **📂 Submenus ilimitados e Auto-Router:** Agrupe recompensas em submenus com botão Voltar e reembolso automático opcional.
- **🎮 Simulador interativo:** Teste em modo seguro ou ao vivo na Twitch, ordene e renomeie mantendo o ID da recompensa.
- **💾 Persistência JSON e Auto-Updater Dual-Channel:** Salvamento atômico em `plugins\sbot_rewardmenu\data\settings.json` e reversão.

## 🚀 Instalação e atualização
1. Copie [`import.sb`](../import.sb) → **Streamer.bot** → **Import** → **Ctrl+V** → **Import**.
2. Abra **`[Reward Menu] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. Adicione o trigger **Twitch → Channel Reward → Reward Redemption** em **`[Reward Menu] - Auto-Router (All Rewards)`**.
4. Abra **`[Reward Menu] - Settings GUI - Open GUI`** → clique direito → **Test Trigger** → salve.
5. Para atualizar, use [`update.sb`](../update.sb) com **Overwrite Existing**.

## 📄 Licença
Veja [LICENSE](../LICENSE).
