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
