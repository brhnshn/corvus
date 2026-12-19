<div align="center">

[![English](https://img.shields.io/badge/Language-English-blue?style=for-the-badge)](design-system.md)
[![Türkçe](https://img.shields.io/badge/Dil-T%C3%BCrk%C3%A7e-red?style=for-the-badge)](design-system.tr.md)

</div>

# Kuzgun · Corvus design system

One dark theme covers the panel, authentication, public status and dialog portals. Both dashboard layouts share it. The screenshots show an isolated fixture.

![Kuzgun](screenshots/dashboard.png)

## Shared primitives

| Source | Responsibility |
|---|---|
| [tokens.css](../src/Corvus.Web/src/kuzgun/tokens.css) | Canvas #08080b, card #111116, text #ededf2, primary action #cbd2da. |
| [shell.css](../src/Corvus.Web/src/kuzgun/shell.css) | Scrollable navigation, 40 px rows and matching selection backgrounds. |
| [controls.css](../src/Corvus.Web/src/kuzgun/controls.css) | Buttons, form fields, selection, disabled states and keyboard focus. |
| [overview.css](../src/Corvus.Web/src/kuzgun/overview.css) | Resource cards, hourly graph and responsive inventory. CPU uses cloud grey, RAM uses teal. |

Use the shared [UI components](../src/Corvus.Web/src/components/ui) and keep requests in [API modules](../src/Corvus.Web/src/api). Use labels alongside status colors. Check keyboard focus, reduced motion, English and Turkish text at 390 px and on a short desktop. A missing sample is not zero.

<img alt="Kuzgun mobile" width="320" src="screenshots/mobile.png" />

## 5. Logo & Brand Mark

- **Master Symbol:** Monochrome silhouette of a raven's head — icon-only geometric design.
- **Wordmark:** "Corvus" in clean geometric typography placed alongside the icon.
