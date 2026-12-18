<p align="center">
  <img src="src/CellPilot/Assets/CellPilot.png" alt="CellPilot Icon" width="96" />
</p>

<h1 align="center">CellPilot <small>v0.8.16</small></h1>

<p align="center">
  <strong>Material 3 Expressive Taskbar Pill, Desktop Widget, Live RF Monitor, Device Controller &amp; Smart Band/PCI/EARFCN Optimizer for 5G/4G CPE Modems</strong><br/>
  Created by <strong>Sina Hardani (سینا حردانی)</strong> · <a href="mailto:sina.hardani1991@gmail.com">sina.hardani1991@gmail.com</a>
</p>

Built natively with **C# / WPF on .NET 8** with **zero external NuGet dependencies**, a unified **Material 3 Expressive** design language (Dark / Light / Auto Windows theme sync, adjustable **Opacity** &amp; live **Background Blur**), a fully customizable **Windows 11 Taskbar Pill**, and bilingual **English (LTR — Inter)** &amp; **Persian (RTL — Vazirmatn)** embedded typography.

---

## Features

### 1. Customizable Windows 11 Taskbar Pill &amp; Flyout (Default Mode)
- Launches cleanly as a matte **Material 3 Expressive stadium pill** anchored to the left side of the Windows 11 taskbar, staying visible over Start Menu / Taskbar clicks and auto-hiding during fullscreen games or videos.
- **11 Toggleable &amp; Reorderable Modules** (configurable in *Settings → Taskbar Pill &amp; Layout*):
  - Live Traffic Bar Equalizer, Status + `5G`/`4G+` Badge + Signal Bars, Download Speed (`↓`), Upload Speed (`↑`), Live Ping (`ms`), Modem Temperature, Connected Devices, Monthly Traffic, SMS Unread Count, Active Bands, and Active Radio Profile.
- **Left-Click** toggles the Material 3 Expressive Flyout panel; **Right-Click** opens a styled Quick Context Menu for instant profile switching, layout customization, Smart RF Optimizer, switching to Desktop Widget mode, pausing polling, or exiting.

### 2. Material 3 Expressive Desktop Widget &amp; 7-Tab Inspector
- Clean tonal surfaces, circular action buttons, expressive Indigo / Rose / Botanical-Green hero tiles, unified **Auto / Dark / Light** theme switching, plus **live Background Blur toggle** and **Surface Opacity slider (35%–100%)** synced across all windows (`MainWindow`, `TaskbarPillWindow`, `SetupWindow`, `OptimizerWindow`).
- **Live Throughput &amp; VPN-Resilient Ping:** Real-time Download/Upload speeds, smooth live **Sparkline chart**, and hybrid **ICMP + TCP handshake RTT fallback** (`443`/`53`/`80`) so Ping keeps working reliably even when a VPN is connected.
- **Deep 4G LTE &amp; 5G NR Signal Telemetry:** `RSRP`, `RSRQ`, `RSSI`, `SINR`, Band, Bandwidth, `PCI`, `EARFCN`, `eNB ID`, `Cell ID`, `QAM/MCS`, `CQI / Rank / BLER`.
- **Connected Devices &amp; Internet Access Control:** Fast 4-second live device refresh (DHCP + Wi-Fi 2.4G/5G with RSSI &amp; link rates) and **1-Click Block / Unblock** to cut or restore internet access per device directly on the modem.
- **Traffic, SMS &amp; Hardware Health:** Session &amp; Monthly data totals, SMS Inbox with UTF-8/Persian decoding &amp; Windows toast notifications, and live Modem Temperature, RAM, Flash, CPU Load, and Uptime.

### 3. Smart Band, CA &amp; PCI/EARFCN Optimizer (`Auto-Benchmark`)
- Automatically discovers supported 4G LTE &amp; 5G NR bands and optionally scans nearby cell towers (`PCI + EARFCN + RSRP`).
- Benchmarks individual bands, automatically synthesizes &amp; tests **Top Carrier Aggregation (CA)** combos (e.g., `B1+B3+B7`), and tests top scanned cells using real time-bounded HTTP Download/Upload (configurable 3s–10s per step, Cloudflare default or custom domestic/private server URLs) + hybrid Ping tests.
- Recommends ready-to-save winning profiles: **Best Download**, **Best Upload**, **Best Gaming (Low Ping)**, and **Best Balanced**.
- **Auto-Rollback Safety Net:** Automatically backs up your active modem radio configuration before testing and restores it if cancelled or finished without applying.

### 4. One-Click Radio Profiles &amp; Session Resilience
- Switch profiles from the **Taskbar Pill right-click menu**, the **Flyout/Widget selector**, the **Profiles Tab**, or the **System Tray submenu**, with a smooth circular progress spinner while the modem re-registers.
- Save the modem's current state (with optional PCI/EARFCN cell lock), build custom manual profiles, or reset anytime with built-in **Auto (Unlock All)**.
- **Passive Telemetry Learning:** Silently tracks top-performing band/PCI combinations during everyday use and lets you save them in one click.
- **Built-in Session Keepalive:** 90-second session keepalive, automatic re-login retry, and diff-only radio mutations prevent disconnects even after long idle periods.

### 5. Portable Unified Config, Security &amp; Multi-Modem Architecture
- **Single Auto-Saved Config (`CellPilot.config.json`):** All preferences, theme, language, and taskbar layout are saved atomically alongside the executable (falling back to `%AppData%\CellPilot\` in read-only directories), with an **Open Config File** shortcut in Settings.
- **Local Credential Encryption:** Modem passwords are never stored in plain text — encrypted locally per Windows user via **Windows DPAPI** (`CryptProtectData`).
- **Extensible Provider Interfaces:** Clean `IModemProvider`, `IRadioControlProvider`, and `IDeviceControlProvider` interfaces make adding new CPE vendors (Huawei HiLink, ZTE, MikroTik, OpenWrt, etc.) straightforward without touching the UI.

---

## Supported Modems

| Vendor | Model / Firmware | Telemetry | Band Lock | PCI/EARFCN Lock | Cell Scan | Device Block |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: |
| **Tozed Kangwei** | ZLT X28 / X28 Series (FW 1.5.x `http.cgi`) | ✅ | ✅ | ✅ | ✅ | ✅ |
| *Community Drivers* | *Huawei HiLink / ZTE / OpenWrt / MikroTik* | *PRs welcome — see [CONTRIBUTING.md](CONTRIBUTING.md)* | | | | |

---

## Build on Windows 11

1. Install [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) if not already installed:
   ```powershell
   winget install Microsoft.DotNet.SDK.8
   ```
2. Run the one-click publish script:
   ```powershell
   .\build.ps1
   ```
   - Produces a versioned single-file executable: `dist\CellPilot 0.8.16.exe`
   - **Preserves your data:** Rebuilding uses a staging folder and never deletes `CellPilot.config.json`, `profiles.json`, or `telemetry.json` in `dist\`.
   - For a fully standalone executable that runs without .NET Desktop Runtime installed:
     ```powershell
     .\build.ps1 -SelfContained
     ```
3. Launch `dist\CellPilot 0.8.16.exe`.

---

## راهنمای فارسی

**CellPilot** یک برنامه و کپسول تسک‌بار بومی و سبک برای ویندوز ۱۱ با طراحی **Material 3 Expressive** (پوسته تاریک، روشن و خودکار هماهنگ با ویندوز) است که اطلاعات زنده مودم‌های 5G/4G را نمایش می‌دهد، اینترنت دستگاه‌های متصل را مدیریت می‌کند و با **بهینه‌ساز هوشمند باند و PCI/EARFCN** بهترین ترکیب فرکانسی را برای دانلود، آپلود یا پینگ پایین کشف و به صورت پروفایل تک‌کلیک روی مودم اعمال می‌کند.

### امکانات کلیدی
- **کپسول تسک‌بار کاملاً قابل شخصی‌سازی (حالت پیش‌فرض):** نمایش روی سمت چپ تسک‌بار ویندوز ۱۱ با ۱۱ ماژول قابل انتخاب و مرتب‌سازی (نمودار زنده، وضعیت و آنتن 5G/4G+، دانلود، آپلود، پینگ، دما، تعداد دستگاه‌ها، ترافیک ماهانه، پیامک‌ها، باند فعال و پروفایل فعال) + منوی کلیک‌راست سریع.
- **پینگ پایدار حتی با VPN فعال:** استفاده از روش ترکیبی ICMP + TCP RTT تا هنگام روشن بودن VPN نیز پینگ به‌درستی نمایش داده شود.
- **مدیریت دستگاه‌های متصل (Block / Unblock):** بروزرسانی سریع دستگاه‌های متصل (هر ۴ ثانیه) و امکان قطع یا وصل کردن اینترنت هر دستگاه با یک کلیک مستقیم از تب دستگاه‌ها.
- **بهینه‌ساز هوشمند باند و PCI:** اسکن دکل‌های اطراف، تست تک‌تک باندها و ترکیب‌های تجمیع فرکانس (CA) تا ۱۰ ثانیه در هر مرحله و پیشنهاد بهترین پروفایل‌های دانلود، آپلود، گیمینگ و متعادل (همراه با بازگشت خودکار تنظیمات در صورت لغو).
- **پروفایل‌های تک‌کلیک و حفظ خودکار نشست:** تعویض پروفایل بدون خطای قطع ارتباط (با Keepalive و ورود مجدد خودکار) همراه با نشانگر چرخشی هنگام اعمال تنظیمات.
- **ذخیره‌سازی یکپارچه و امن:** ذخیره خودکار تمام تنظیمات در فایل `CellPilot.config.json` در کنار فایل اجرایی (و رمزنگاری امن پسورد مودم با Windows DPAPI)، بدون پاک شدن فایل‌های تنظیمات و پروفایل‌ها هنگام بیلد مجدد.
- **دوزبانه کامل با فونت اختصاصی:** پشتیبانی از **فارسی (راست‌چین با فونت Vazirmatn)** و **انگلیسی (چپ‌چین با فونت Inter)**.

### شروع سریع
1. در اولین اجرا مدل مودم، آدرس `IP`، نام کاربری و رمز عبور پنل مودم را وارد و تست کنید.
2. از تب تنظیمات (`⚙`) می‌توانید زبان (فارسی / انگلیسی)، پوسته (`Auto` / `Dark` / `Light`) و چیدمان گزینه‌های کپسول تسک‌بار را شخصی‌سازی کنید.
3. با کلیک روی `✨` (یا از منوی کلیک‌راست کپسول تسک‌بار) بهینه‌ساز هوشمند باند و PCI را اجرا کنید.

---

## License

MIT License — see [LICENSE](LICENSE).
