# Fase 0: resultados de los spikes

Equipo de prueba: Windows 11 Pro 24H2 (26100), dos monitores de 2560×1440:
- Samsung Odyssey G60F, principal (`SAM7981`);
- ASUS VG27AQ1A, secundario (`AUS2707`).

También corren DisplayFusion (con su barra en el monitor 2) y TranslucentTB.

Todos los spikes están en `spikes/MultiBar.Spikes`:

```
MultiBar.Spikes <monitors|mmtaskbar [--toggle]|start|flyouts|flyouts2|trayuia|windows|shell [s]>
```

| # | Pregunta | Resultado | Decisión |
|---|---|---|---|
| — | ¿Identificador estable del monitor? | ✅ DisplayConfig da una ruta estable por monitor, p. ej. `\\?\display#aus2707#…uid28930#{…}`. | Clave = ruta del dispositivo; respaldo = hardware ID (`AUS2707`). |
| 1 | ¿`MMTaskbarEnabled` + `WM_SETTINGCHANGE "TraySettings"` se aplica en vivo? | ❌ No, al menos al pasar de 0 a 1. Explorer no crea `Shell_SecondaryTrayWnd` sin reiniciarse. | Primera ejecución: si el valor es 1, pedir confirmación, ponerlo en 0 y reiniciar Explorer. No se restaura al salir (obligaría a reiniciar Explorer); hay un comando "Restaurar barras nativas". En este equipo ya está en 0. |
| 2 | ¿Inicio en un monitor concreto con `IImmersiveLauncher.ConnectToMonitor`? | ✅ Abre centrado en el monitor pedido (X=3411 en el monitor 2). En 24H2 el menú Inicio lo aloja `SearchHost` (`Windows.UI.Core.CoreWindow`, título "Buscar"). | Usar `StartMenuLauncher`, con la tecla Win como respaldo. |
| 3 | ¿Tray en modo tee (convivencia)? | ✅ Nuestro `Shell_TrayWnd` queda primero. Al difundir `TaskbarCreated` recibimos 18 iconos. El tray de Explorer conserva sus 3 iconos visibles antes, durante y después (verificado por UI Automation). | Modo `CoexistWithExplorer` en el fork de ManagedShell. |
| 4 | ¿Progreso/overlay en modo tee? | ✅ De nuestro lado: recibimos `SetProgressState`/`SetProgressValue` y overlays (Core Temp) mediante nuestro `TaskbandHWND`, y se reenvían a la ventana de Explorer. ⏳ Falta confirmar visualmente que la barra nativa también lo muestra. | Mantener el proxy tee. |
| 5 | ¿En qué monitor abren Configuración rápida / Centro de notificaciones? | ❌ Siempre en el principal, esté donde esté el cursor, sea con Win+A, Win+N o `ms-actioncenter:`. | Ver 5b. |
| 5b | ¿Alternativas? | ✅ `SetWindowPos` mueve `ControlCenterWindow` (ShellHost) y el Centro de notificaciones al monitor 2, y se quedan ahí. ✅ `ImmersiveShellHelper.ShowClockFlyout`/`ShowSoundFlyout`/`ShowNetworkFlyout` con un rectángulo ancla en el monitor 2 abren anclados ahí en 24H2. | Reloj → flyout de calendario anclado. Volumen → flyout de volumen anclado. Red → flyout de red anclado. Configuración rápida y notificaciones → abrir y mover la ventana a nuestro monitor. |

## Hallazgos adicionales

- **Toda la actividad pasa por nuestro hilo.** Con nuestro `Shell_TrayWnd` primero, las llamadas de tray y AppBar de *todo el sistema* pasan por nuestro hilo de UI. Con DisplayFusion corriendo son ~30 mensajes AppBar por segundo (`ABM_GETTASKBARPOS`, `ABM_GETSTATE`, `ABM_QUERYPOS`).
  - Una llamada bloqueante hacia Explorer desde ese hilo (UI Automation en el spike) dejó al proceso trabado.
  - **Regla:** el hilo dueño del `Shell_TrayWnd` nunca hace llamadas bloqueantes a otros procesos. Mover el tray a un hilo propio sigue pendiente (ver PLAN).
- **`ITaskList_Deleted`.** Claude y Discord tienen esa marca de ventana, que pone `ITaskbarList::DeleteTab`. Probablemente la puso DisplayFusion para sacarlas de la barra principal. `ApplicationWindow.CanAddToTaskbar` de ManagedShell respeta esa marca, así que esas ventanas no aparecerían en nuestras barras.
  - Con `MMTaskbarEnabled=0`, la barra nativa principal muestra las ventanas de **todos** los monitores. Para que cada barra sea independiente, MultiBar debe hacer lo mismo que DisplayFusion: `DeleteTab` en la barra principal para las ventanas de los secundarios, y `AddTab` cuando vuelven. También debe ignorar la marca en las ventanas que él mismo borró.
  - **Hay que desactivar la barra de DisplayFusion al usar MultiBar.**
- **Ventanas que se ocultan.** Core Temp recibe `HSHELL_WINDOWDESTROYED` mientras la ventana sigue existiendo, porque se oculta al tray. Es un comportamiento esperado.

## Hallazgos durante la implementación

- **`ITaskbarList::AddTab`/`DeleteTab`** envían mensajes de shell hook (`WINDOWCREATED`/`WINDOWDESTROYED`) directo a la ventana de `TaskbandHWND`.
  - En modo convivencia esa ventana tiene que ser distinta de la ventana de shell hook. Si no, esos pedidos se toman por eventos reales y nunca llegan a Explorer.
  - Algunas apps (Chromium, Electron) llaman a `AddTab` por su cuenta. Por eso el filtro de la barra principal las bloquea para las ventanas de los monitores secundarios, y revisa cada 3 s.
- **`IAppVisibilityEvents` de ManagedShell no tenía `[PreserveSig]`** y el proceso se caía (AccessViolation) al abrirse Inicio. Todas las interfaces de callback COM tienen que llevar `[PreserveSig]`.
- **Agrupación por app:** muchas apps fijan su AUMID para todo el proceso (Electron) o implícitamente (Explorador), y no se ve como propiedad de la ventana. `IApplicationResolver` (no documentado; CLSID `660B90C8-73A9-4B58-8CAE-355B7F55341B`, IID Win8+ `DE25675A-…`) devuelve el mismo ID con el que agrupa Explorer.
- **Menú Inicio en 24H2:** lo aloja `SearchHost`. Se ubica según el primer `Shell_TrayWnd` que encuentra, así que hay que mover el `Shell_TrayWnd` oculto de MultiBar a la barra antes de abrirlo.
- **Arrastrar desde Inicio:** el menú Inicio arrastra un "Shell IDList Array", no archivos.
- **Configuración rápida (ShellHost, `ControlCenterWindow`):**
  - Siempre se abre en el monitor principal.
  - Se reporta como cloaked aunque esté visible.
  - Si se mueve apenas aparece en primer plano (~70 ms), queda abierta en el otro monitor.
  - Moverla antes de abrirla no sirve: al abrirse vuelve al principal.
- **Buscar (Win+S)** también abre siempre en el principal. La ventana de `SearchHost` pasa a primer plano en ~30 ms y se puede mover.
- **Flyouts con aspecto nativo:** popup con ventana propia (no layered) + `DWMWA_SYSTEMBACKDROP_TYPE = 3` (acrílico) + esquinas redondeadas de DWM + un tinte oscuro encima.
- **El tema Fluent de WPF (`ThemeMode`) le pone Mica (`DWMWA_SYSTEMBACKDROP_TYPE = 2`) a cada ventana.**
  - Mica se ve gris plano (#202020 en oscuro) cuando la ventana no está activa, y una barra o un flyout que no toma el foco nunca lo está.
  - Por eso la ventana de miniaturas usa `ThemeMode="None"` y acrílico propio.
  - En la barra, el acento de `SetWindowCompositionAttribute` se dibuja por encima de Mica.
- **Fondo de la barra:** `DwmExtendFrameIntoClientArea(-1)` + fondo WPF transparente + acento de `SetWindowCompositionAttribute`, igual que hace TranslucentTB con la barra de Explorer:
  - "clear" → `ACCENT_ENABLE_TRANSPARENTGRADIENT`, "blur" → `BLURBEHIND`, "acrylic" → `ACRYLICBLURBEHIND`.
  - Sin acento se ve el color de Mica, no el escritorio.
- **TranslucentTB** guarda su configuración en `%LocalAppData%\Packages\*TranslucentTB*\RoamingState\settings.json` (JSON con comentarios). Los colores son `#RRGGBBAA`, con el alfa al final.
- **Ventanas creadas con `EnsureHandle()`:** en `OnSourceInitialized`, `PresentationSource.FromVisual(this)` todavía es null. Hay que usar `HwndSource.FromHwnd(handle)`.
- **Miniaturas:** `DwmRegisterThumbnail` sobre una ventana propia `WS_EX_NOACTIVATE`, así hacer clic en una miniatura no cambia la ventana activa. Aero Peek usa `DwmpActivateLivePreview` (ordinal 113) con la barra como ventana que llama; las barras y el flyout están excluidos de Peek.
- **Pantalla completa por monitor:** `FullScreenHelper` de ManagedShell ya lo resuelve. La Herramienta Recortes abre una ventana a pantalla completa por monitor, y solo la barra de ese monitor se aparta.
- **El Centro de notificaciones se reabre donde quedó su ventana.** Windows no la recoloca al abrirla, así que si MultiBar la movió al monitor 2, el reloj de la barra principal también la abría ahí.
  - MultiBar la devuelve al monitor principal cuando se cierra, y al iniciar (por si quedó movida de una sesión anterior).
  - Las ventanas de los paneles cerrados están "cloaked" y `EnumWindows` no las lista; `FindWindowEx` sí.
- **WPF impide la opacidad por ventana:** quita `WS_EX_LAYERED` en `WM_STYLECHANGING` a las ventanas sin `AllowsTransparency`. Por eso el flyout de miniaturas anima la posición de la ventana (sube al aparecer, se desliza al cambiar de app) y desvanece el contenido WPF y la opacidad de las miniaturas de DWM; el acrílico no se puede desvanecer.
- **Iconos que se reacomodan:** `SlideAnimator` compara la posición de cada botón tras cada pasada de layout y anima la diferencia con un `TranslateTransform` (técnica FLIP).
- **Por qué "moría" la barra (2026-10-03):**
  - No iniciaba con Windows: tras un reinicio nadie la abría.
  - Se lanzaba desde una sesión de la app de Claude y se cerraba junto con esa app.
  - Solución: copia instalada, registro de inicio hecho por la propia app y un proceso guardián (`Supervisor`).
- **Consolas dentro de una app empaquetada (MSIX):** sus procesos escriben `HKCU` y las carpetas nuevas de `%LocalAppData%` en copias privadas del paquete.
  - `MMTaskbarEnabled=0` escrito desde ahí nunca llegó al registro real; la barra nativa secundaria seguía activa hasta que la versión instalada lo cambió.
  - Para ejecutar "de verdad" hay que lanzar a través del Explorador (`scripts/start-detached.ps1`).
- **Una segunda instancia (`--exit`) guardaba la configuración por defecto al salir** y podía pisar la real. Ahora solo guarda quien llegó a cargarla.
- **Códigos de salida:** 0 = cierre pedido; 2 = la app se cerró sin que nadie lo pidiera. El guardián relanza la barra con cualquier código distinto de 0.
