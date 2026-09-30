# MultiBar

Barra de tareas independiente para cada monitor secundario en Windows 11:
botón Inicio, apps ancladas por monitor, botones de las ventanas de ese monitor,
tray de notificaciones, iconos de sistema y reloj. Cada barra es un AppBar real.

La barra nativa de Windows se mantiene en el monitor principal.

- Plan de ejecución: [docs/PLAN.md](docs/PLAN.md)
- Resultados de las pruebas de concepto: [docs/SPIKES.md](docs/SPIKES.md)

## Requisitos
- Windows 11 (probado en 24H2)
- SDK de .NET 10

## Compilar
```
dotnet build MultiBar.slnx
```

## Desarrollo
- `scripts/dev-restart.sh` cierra MultiBar, lo recompila y lo vuelve a abrir con `--debug`.
- Con `--debug`, el log detallado queda en `%LocalAppData%\MultiBar\logs\MultiBar.log`.
- Con `--debug`, activar el evento `Local\MultiBar.Debug.Thumbnails` muestra u oculta las miniaturas del primer botón con ventanas. Sirve para revisarlas sin mover el mouse.
- `settings.json.bak`, junto a `settings.json`, guarda la configuración anterior al último cambio.
