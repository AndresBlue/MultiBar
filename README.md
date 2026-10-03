# MultiBar

Barra de tareas independiente para cada monitor secundario en Windows 11:
botón Inicio, apps ancladas por monitor, botones de las ventanas de ese monitor,
tray de notificaciones, iconos de sistema y reloj. Cada barra es un AppBar real.

La barra nativa de Windows se mantiene en el monitor principal.

- Plan de ejecución: [docs/PLAN.md](docs/PLAN.md)
- Resultados de las pruebas de concepto: [docs/SPIKES.md](docs/SPIKES.md)

## Requisitos
- Windows 11 (probado en 24H2 y 25H2)
- SDK de .NET 10 (solo para compilar; la copia instalada es autocontenida)

## Instalar
```
powershell -ExecutionPolicy Bypass -File scripts\install.ps1
```
- Publica una versión Release en `%LocalAppData%\Programs\MultiBar`, crea el acceso directo del menú Inicio y la inicia.
- Se usa igual para actualizar: cierra la versión que esté corriendo y la reemplaza.
- `scripts\uninstall.ps1` la quita (la configuración en `%LocalAppData%\MultiBar` se conserva).

## Cómo se mantiene en marcha
- **Inicia con Windows.** La propia app se registra en `HKCU\...\Run` cada vez que arranca (ajuste "Iniciar MultiBar con Windows", activado por defecto).
- **Guardián.** `MultiBar.exe` sin argumentos es un proceso liviano que lanza la barra (`MultiBar.exe --bar`) y la vuelve a lanzar si se cae, la matan o deja de responder por 30 s. Si la barra falla 5 veces en 2 minutos, espera 30 s entre intentos.
- **Cierre a propósito.** "Salir de MultiBar", `MultiBar.exe --exit` o cerrar la sesión de Windows cierran también al guardián.
- Registro del guardián: `%LocalAppData%\MultiBar\logs\Supervisor.log`.

## Compilar
```
dotnet build MultiBar.slnx
```

## Desarrollo
- `scripts/dev-restart.sh` cierra MultiBar (instalado o de desarrollo), compila la versión Debug y la abre con `--debug`. Al terminar, `scripts\install.ps1` deja corriendo de nuevo la versión instalada.
- Los scripts inician MultiBar a través del Explorador (`scripts/start-detached.ps1`), no como hijo de la consola. Una consola que corre dentro de una app empaquetada (por ejemplo, la app de Claude) ve copias privadas del registro y de `%LocalAppData%`, y sus procesos se cierran con ella.
- Con `--debug`, el log detallado queda en `%LocalAppData%\MultiBar\logs\MultiBar.log`, y MultiBar no toca el registro de inicio con Windows.
- Con `--debug`, activar el evento `Local\MultiBar.Debug.Thumbnails` muestra u oculta las miniaturas del primer botón con ventanas. Sirve para revisarlas sin mover el mouse.
- `settings.json.bak`, junto a `settings.json`, guarda la configuración anterior al último cambio.
