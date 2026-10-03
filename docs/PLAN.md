# Plan: MultiBar — barra de tareas independiente por monitor (Windows 11)

## Contexto
Windows 11 puede mostrar la barra en todos los monitores, pero las secundarias no tienen tray completo,
no permiten anclajes distintos por monitor y dependen de la principal. Queremos una app ligera
(como DisplayFusion, pero solo la barra) que ponga en cada monitor secundario una barra estilo
Windows 11 con: botón Inicio, apps ancladas propias de ese monitor, botones de las ventanas abiertas
en ese monitor, tray de notificaciones, iconos de sistema y reloj. Cada barra se registra como
**AppBar real**, así Windows le reserva espacio (maximizar y Snap la respetan).

Decisiones del usuario: C#/WPF · solo monitores secundarios (la barra nativa sigue en el principal) ·
cada barra muestra solo las ventanas de su monitor · estilo Windows 11.
Ajuste técnico: se usa **.NET 10 LTS** en vez de .NET 8, porque el soporte de .NET 8 termina el 10-nov-2026.
Sigue siendo C#/WPF, y ManagedShell ya publica una versión compilada para net10.

## Enfoque base
- **ManagedShell** (github.com/cairoshell/ManagedShell, Apache-2.0, activo: v0.0.374 del 2026-09-18).
  Es la librería que usa RetroBar y ya resuelve lo más difícil:
  - AppBar (`AppBarWindow`, `AppBarManager`).
  - Seguimiento de ventanas (`TasksService`, `ApplicationWindow`), incluidos iconos UWP y progreso/overlay.
  - Tray (`TrayService`, `NotificationArea`, `NotifyIcon`).
  - Helpers: `IconHelper`, `ShellHelper`, `AppVisibilityHelper`, `FullScreenHelper`.
- **Se usa como fork en un submódulo git, no como NuGet.** ManagedShell está pensado para *reemplazar*
  a Explorer, y dos de sus servicios le quitan cosas a la barra nativa principal:
  - `TrayService` intercepta los iconos y no los reenvía a Explorer: el tray del monitor principal quedaría vacío.
  - `TasksService` redirige `TaskbandHWND` y llama a `SetTaskmanWindow`: la barra principal perdería
    las barras de progreso y quizá otras funciones.
  - Solución: agregar al fork un modo **`CoexistWithExplorer`** ("tee"), con cambios pequeños y
    localizados en esos dos servicios. Se puede proponer upstream como PR.
- **Código de RetroBar que se porta** (Apache-2.0, con atribución en `NOTICE`):
  - `Utilities/WindowManager.cs`: una barra por pantalla y manejo de cambios de monitores.
  - `Utilities/StartMenuMonitor.cs`: abrir Inicio en un monitor concreto y detectar si está abierto.
  - `Controls/TaskList.xaml.cs`: el filtro `Tasks_Filter` por `HMonitor`.
  - `Controls/TaskThumbnail.xaml.cs`: miniaturas con DWM.
  - `Utilities/ExplorerMonitor.cs`: recuperarse cuando Explorer se reinicia.

## Estructura
```
MultiBar/
  external/ManagedShell/            (submódulo → fork, rama multibar)
  src/MultiBar/                     (WPF, net10.0-windows, PerMonitorV2)
    App.xaml(.cs)                   instancia única, ShellManager(config coexist), ciclo de vida
    Bars/BarManager.cs              1 TaskbarWindow por monitor secundario; cambios de pantalla/DPI/Explorer
    Bars/TaskbarWindow.xaml(.cs)    subclase de AppBarWindow; layout Win11
    Controls/  StartButton, TaskButton, TaskList, TrayArea, TrayOverflowFlyout,
               VolumeIcon, NetworkIcon, BatteryIcon, Clock, ShowDesktopButton, TaskThumbnail
    Services/NativeTaskbarController.cs  apaga/restaura "barra en todas las pantallas"
    Services/MonitorIdentity.cs          ID estable del monitor (DisplayConfig + EDID)
    Services/PinStore.cs                 anclajes por monitor (JSON)
    Services/AppIdentity.cs              clave de agrupación (AUMID o ruta del exe); ITaskCategoryProvider
    Services/Launcher.cs                 abrir .lnk/.exe/AUMID en el monitor de la barra
    Services/StartMenuLauncher.cs        port de StartMenuMonitor (IImmersiveLauncher)
    Services/SystemStatus/*.cs           volumen (CoreAudio), red (NetworkListManager), batería
    Services/ThemeService.cs             claro/oscuro, acento, fondo acrílico/Mica
    Settings/SettingsWindow.xaml + %LocalAppData%\MultiBar\settings.json
  spikes/                           pruebas de concepto de la fase 0
  tests/MultiBar.Tests/             xUnit
```

## Fases de ejecución

### Fase 0: Spikes de riesgo en 24H2 (antes de construir)
Cada spike es una app de consola o WPF mínima dentro de `spikes/`. Su resultado define qué variante se usa.
1. **Barras secundarias nativas.** Escribir `HKCU\...\Explorer\Advanced\MMTaskbarEnabled=0` y difundir
   `WM_SETTINGCHANGE "TraySettings"`. ¿Se aplica sin reiniciar Explorer? Si no, reiniciar Explorer
   pidiendo confirmación al usuario.
2. **Inicio en un monitor concreto.** Usar `IImmersiveShell` → `IImmersiveLauncher.ConnectToMonitor`
   + `ShowStartView` (el método de RetroBar/ExplorerPatcher). ¿24H2 lo respeta? Alternativa: enfocar
   la barra de ese monitor y enviar la tecla Win.
3. **Tray en modo tee.** Crear un `Shell_TrayWnd` oculto y en primer lugar del orden Z, y reenviar todo
   a Explorer. Comprobar:
   - el tray principal no pierde iconos ni clics,
   - nuestra copia recibe los iconos al difundir `TaskbarCreated`,
   - qué pasa con apps elevadas.
4. **Progreso en modo tee.** Proxy de `TaskbandHWND` que lee los mensajes y los reenvía al
   `TaskbandHWND` original de Explorer. Las dos barras deben mostrar el progreso.
5. **Paneles del sistema.** ¿En qué monitor abren Win+A, Win+N, `ms-actioncenter:` y
   `ms-actioncenter:controlcenter/true` cuando los dispara una app externa?

**Hito:** tabla de resultados con la variante elegida para cada punto.

### Fase 1: Esqueleto y AppBars
- Solución, submódulo del fork, mutex de instancia única, settings JSON y logging a archivo.
- `NativeTaskbarController`:
  - guarda el valor original de `MMTaskbarEnabled`, lo pone en 0 y lo restaura al salir;
  - acepta la opción `--restore` para recuperar el valor tras un cierre inesperado.
  - No se usa `ExplorerHelper.HideExplorerTaskbar`, porque ocultaría también la barra principal.
- `BarManager` (port de `WindowManager`):
  - crea una `TaskbarWindow` por cada pantalla con `!Primary`;
  - las recrea ante `WM_DISPLAYCHANGE`/`WM_DEVICECHANGE`;
  - también las recrea si cambia el DPI de un monitor, porque en Win11 las tool windows no reciben
    `WM_DPICHANGED`;
  - ante `TaskbarCreated` (Explorer reinició) reaplica todo.
- Barra vacía de 48 DIP abajo; `ExplorerHelper.HideExplorerTaskbar=false`.
- **Hito:** en cada secundario una ventana maximizada respeta la barra; conectar y desconectar
  monitores funciona; ojo con el issue #97 de ManagedShell (reserva de espacio de más).

### Fase 2: Botones de tareas por monitor
- Modo coexist en `TasksService` del fork:
  - sin `SetTaskmanWindow`;
  - `TaskbandHWND` como proxy tee (según el spike 4).
- Cada barra usa su propia vista de `Tasks.CreateGroupedWindowsCollection()`, filtrada por
  `window.HMonitor == barra.HMonitor` (ya se actualiza en vivo con `HSHELL_MONITORCHANGED`).
- Agrupación con `ITaskCategoryProvider`: AUMID de la ventana (`PKEY_AppUserModel_ID`); si no hay,
  AUMID del proceso; si tampoco, ruta del exe. Las UWP se resuelven vía el `CoreWindow` hijo de
  `ApplicationFrameHost`.
- Botón estilo Win11:
  - icono de 24 px con indicador inferior (corto si está en segundo plano, largo y de color de acento
    si está activa);
  - parpadeo con `HSHELL_FLASH`;
  - progreso y overlay.
- Interacciones:

  | Acción | Resultado |
  |---|---|
  | clic | activa o minimiza |
  | clic medio | nueva instancia |
  | hover | miniatura con `DwmRegisterThumbnail` |
  | Shift+clic derecho | menú de sistema de la ventana |
  | clic derecho | menú propio: abrir nueva instancia, anclar/desanclar en esta barra, cerrar ventana(s) |

- **Hito:** mover una ventana entre monitores mueve su botón de barra.

### Fase 3: Anclaje independiente por monitor
- `MonitorIdentity`:
  - clave = `monitorDevicePath` de `DisplayConfigGetDeviceInfo(GET_TARGET_NAME)`;
  - respaldo 1: fabricante + producto + serie del EDID (`WmiMonitorID`);
  - respaldo 2: nombre + posición.
  - Nunca usar `\\.\DISPLAYn` ni `HMONITOR`, que cambian.
- `PinStore`: `pins[monitorKey] = [{kind: lnk|exe|aumid, path, args, aumid, name, order}]` en
  settings.json, con escritura atómica.
- Anclados y abiertos en la misma fila, estilo Win11: el anclado se "enciende" cuando su clave de
  agrupación tiene ventanas en ese monitor.
- Formas de anclar:
  - desde el menú del botón;
  - arrastrando un `.lnk` o `.exe` a la barra;
  - desde un selector de `shell:AppsFolder` para apps UWP.
- Reordenar arrastrando.
- Importación opcional desde `%AppData%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar`.
  Solo trae los `.lnk`; las UWP se re-anclan con el selector.
- `Launcher`:
  - `ShellExecuteEx` con `SEE_MASK_HMONITOR` apuntando al monitor de la barra;
  - las UWP con `IApplicationActivationManager`;
  - opción (activa por defecto) de mover al monitor de la barra la primera ventana nueva de lo
    que se lanzó desde ella, si aparece en otro monitor antes de 5 s.
- **Hito:** un anclaje hecho en el monitor 2 no aparece en el 3, y vuelve tras desconectar y
  reconectar el monitor.

### Fase 4: Inicio y botones de sistema
- `StartButton` → `StartMenuLauncher.ShowStartMenu(barHwnd)`; si falla, tecla Win (según el spike 2).
- El estado "presionado" sale del sondeo de `IAppVisibility.IsLauncherVisible` cada 100 ms, filtrado
  por monitor.
- Antes de abrir se mueve el `Shell_TrayWnd` oculto al rectángulo de esta barra (`SetTrayHost` de RetroBar).
- Clic derecho en Inicio → menú Win+X.
- Búsqueda: `ShellHelper` "show start search" (ManagedShell #171). Vista de tareas: Win+Tab.

### Fase 5: Tray en modo tee
- Cambio en el fork (`TrayService`, modo coexist), sin cambiar nada más:
  - **dwData=1:** se procesa para el modelo **y además** se reenvía a Explorer. Al app se le
    devuelve éxito si cualquiera de los dos lo aceptó.
  - **dwData=0:** se reenvía tal cual.
  - **dwData=3 (GetRect):** se responde con el rectángulo del icono en nuestra barra solo si el
    usuario interactuó con él ahí hace menos de 2 s; si no, se reenvía a Explorer.
- La ventana del tray corre en un **hilo STA dedicado** con su propio bucle de mensajes. Al reenviar
  usa `SendMessageTimeout(SMTO_ABORTIFHUNG)` y pasa las actualizaciones a la UI con `BeginInvoke`.
  Así un cuelgue de la UI no bloquea el tray de todo el sistema.
- El `Shell_TrayWnd` oculto copia el rectángulo de la barra principal, para que las apps que hacen
  `GetWindowRect(FindWindow("Shell_TrayWnd"))` sigan viendo la principal.
- `TrayArea`:
  - muestra los iconos "promovidos" que marca Windows en
    `HKCU\Control Panel\NotifyIconSettings\<id>\IsPromoted`; el resto va al flyout "^";
  - filtra los GUID de sistema `7820ae7x-…` (volumen, red, energía, etc.);
  - los clics usan la lógica de `NotifyIcon` (NOTIFYICON_VERSION_4, `NIN_SELECT`,
    `AllowSetForegroundWindow`).
- **Hito:** el mismo icono (ej. Discord) funciona en la barra nativa y en la nuestra, y su menú
  aparece junto a la barra donde se hizo clic.

### Fase 6: Iconos de sistema, reloj y mostrar escritorio
| Elemento | Implementación | Rueda del mouse | Clic |
|---|---|---|---|
| Volumen | `IAudioEndpointVolume` + callback + `IMMNotificationClient` | cambia el volumen | Configuración rápida |
| Red | `INetworkListManagerEvents` / `ConnectionProfile.GetSignalBars` | — | Configuración rápida |
| Batería | `GetSystemPowerStatus` + `RegisterPowerSettingNotification`; se oculta en equipos sin batería | — | Configuración rápida |
| Reloj y fecha | `ClockService` sin DispatcherTimer por segundo: se reprograma al cambio de minuto | — | centro de notificaciones/calendario |

- "Mostrar escritorio" por monitor: minimiza solo las ventanas de ese monitor; un segundo clic las restaura.

### Fase 7: Pulido Win11, configuración y distribución
- `ThemeService`:
  - tema claro/oscuro (`SystemUsesLightTheme`, `WM_SETTINGCHANGE "ImmersiveColorSet"`) y color de acento;
  - fondo con `DWMWA_SYSTEMBACKDROP_TYPE` (acrílico), con color sólido como respaldo;
  - fuente Segoe UI Variable e iconos Segoe Fluent Icons.
- Alineación centrada/izquierda y ocultar la barra cuando una app a pantalla completa ocupa su monitor
  (`FullScreenHelper`).
- Ventana de configuración: habilitar por monitor, alineación, reloj, tray, botón Inicio, mover
  ventanas nuevas, importar anclajes.
- Inicio con Windows (`HKCU\...\Run`).
- Publicación self-contained win-x64 y win-arm64 en un solo archivo (`dotnet publish`); instalador
  Inno Setup opcional, que al desinstalar restaura `MMTaskbarEnabled`.

### Fase 8 (opcional, más adelante)
- Jump lists: con las interfaces no documentadas `IAutomaticDestinationList` e
  `IInternalCustomDestinationList` (las usa Files app), o leyendo los archivos `*.automaticDestinations-ms`.
- Botones de la barra de herramientas de la miniatura (PR #152 de ManagedShell).
- Auto-ocultar.

## Riesgos y limitaciones conocidas
- **APIs no documentadas** (Inicio por monitor, `TaskbandHWND`, `Shell_TrayWnd` falso) que una
  actualización de Windows puede romper. Todas tienen alternativa (tecla Win, sin progreso, tray
  solo nativo) y se registran en el log.
- **Apps que no reaccionan a `TaskbarCreated`** (ej. NVIDIA App) no aparecen en nuestro tray hasta
  reiniciarse. Siguen apareciendo en el tray nativo.
- **Otras apps que buscan `Shell_TrayWnd`** (TranslucentTB, etc.) encontrarán el nuestro. Por eso se
  reenvía todo y se copia el rectángulo de la barra principal.
- **Win11 centra el menú Inicio** según la alineación de la barra nativa.
- **Win+1…9** siguen en manos de la barra principal.
- **Apps elevadas:** la interacción puede estar limitada (UIPI); se valida en el spike 3.

## Pruebas unitarias
`tests/MultiBar.Tests` (xUnit):
- serialización y migración de `PinStore`;
- emparejamiento de `MonitorIdentity` (con datos simulados de rutas y EDID);
- resolución de la clave de `AppIdentity`;
- parseo de `NOTIFYICONDATA` a partir de bytes fijos (32 y 64 bits);
- regla de decisión de GetRect.

## Verificación
- `dotnet build`, `dotnet test` y ejecución de cada spike de la fase 0 con su tabla de resultados.
- Checklist manual con 2 o más monitores en 24H2:
  1. Una ventana maximizada en un secundario no tapa la barra; Snap la respeta.
  2. Al mover una ventana de monitor, su botón cambia de barra; los minimizados quedan en su monitor.
  3. Anclar en el monitor 2 no afecta al 3. Tras desconectar y reconectar, o reiniciar, los anclajes
     vuelven. Lanzar desde la barra 2 abre la app en el monitor 2.
  4. Inicio abre en el monitor de la barra usada y el botón refleja su estado.
  5. Los iconos del tray aparecen y funcionan en la barra nativa y en la nuestra, con el menú junto a
     la barra usada.
  6. Volumen, red, batería y reloj se actualizan en vivo; los clics abren los paneles.
  7. Reiniciar Explorer (`taskkill /f /im explorer.exe` y luego `explorer.exe`) → todo se recupera
     solo.
  8. Matar MultiBar → el tray y el progreso nativos siguen intactos. `MultiBar --restore` devuelve las
     barras secundarias nativas.
  9. Cambiar la escala de un monitor y el tema claro/oscuro → la barra se adapta.
  10. Un juego o video a pantalla completa en un secundario oculta solo esa barra.

## Estado (2026-10-03)

| Fase | Estado |
|---|---|
| 0: Spikes | ✅ (ver SPIKES.md) |
| 1: Esqueleto y AppBars | ✅ |
| 2: Tareas por monitor | ✅ Agrupación como Windows, filtro de la barra principal, animaciones, miniaturas en vivo con Aero Peek. |
| 3: Anclaje por monitor | ✅ Menú, arrastrar archivos o desde Inicio, importar, abrir en el monitor de la barra, reordenar arrastrando. |
| 4: Inicio y botones | ✅ Inicio en su monitor, Win+X, Buscar en su monitor. |
| 5: Tray | ✅ Tray en convivencia, visibilidad de iconos como Windows, flyout nativo, arrastrar iconos. |
| 6: Iconos de sistema y reloj | ✅ Red, volumen y batería; Configuración rápida y notificaciones en el monitor de la barra; mostrar escritorio. |
| 7: Pulido | ✅ Fondo automático (igual que TranslucentTB o Windows), acrílico, transparente o sólido; se aparta ante apps a pantalla completa en su monitor; instalación con `scripts/install.ps1`, inicio con Windows y guardián que la relanza. |
| 8: Opcional | ⏳ **Pendiente:** jump lists, auto-ocultar. |
