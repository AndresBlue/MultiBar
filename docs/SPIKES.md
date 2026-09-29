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
