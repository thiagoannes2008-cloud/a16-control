# A16 Control

Sustituto ligero de GIGABYTE Control Center para el **GIGABYTE GAMING A16 3WH** (SKU GA63WH).
Es un solo `.exe` de 70 KB, vive en la bandeja del sistema y no necesita instalar nada.

![Panel](captura.png)

## Qué hace

- **Gráfica NVIDIA con un clic**: la apaga de verdad (desaparece de Windows y deja de gastar) o la enciende.
- **Automática**: al desenchufar, la apaga; al enchufar, la enciende. Si algún programa la está usando,
  no lo cierra: espera a que la suelte y entonces la apaga.
- **Modos de rendimiento** (Silencioso, Equilibrado, Gaming y Turbo), con un modo para cuando está enchufado y otro para la batería.
  Cada modo ajusta los ventiladores, los vatios de la CPU (los mismos que usa GCC para este modelo) y el modo de energía de Windows.
- **Límite de carga** de la batería: 60, 70, 80, 90 o 100 %.
- Temperaturas de la CPU y la GPU, RPM de los ventiladores y consumo de la batería.
- Diagnóstico con todos los valores de la BIOS y el cambio de MUX (híbrido o solo dGPU, con reinicio).

El icono de la bandeja es **verde** con la gráfica encendida y **gris** con ella apagada. La letra indica el modo (S, E, G o T).
Clic izquierdo: abre el panel. Clic derecho: menú rápido.

## Uso

1. Ejecuta `dist\A16Control.exe` y acepta el aviso de administrador (hace falta para hablar con la BIOS).
2. Si GCC está abierto, el panel lo avisa: «Cerrarlo y quitarlo del inicio» desactiva su tarea de arranque, sin borrar nada.
3. Activa «Arrancar con Windows». Se crea una tarea programada que la abre ya elevada, sin aviso de UAC,
   y que funciona también con batería.

Configuración y registro: `%APPDATA%\A16Control\` (`config.ini`, `registro.txt`).
`A16Control.exe --diag` guarda un informe en `diagnostico.txt`.

## Cómo funciona

Usa la interfaz WMI de la BIOS (`root\WMI`, clases `GB_WMIACPI_Get` y `GB_WMIACPI_Set`) con las mismas llamadas y valores que GCC 26.x:

| Función | Llamadas |
|---|---|
| Apagar la dGPU | desactiva `ACPI\NVDA0820\NPCF`, `SetNvPowerConfig(3)` y `pnputil /scan-devices` |
| Encender la dGPU | `SetNvPowerConfig(4)`, `pnputil /scan-devices` y reactiva NPCF |
| MUX | `SetPEG2orSG2`: 0 = híbrido, 1 = solo dGPU |
| Ventiladores | `SetFixedFanStatus`, `SetStepFanStatus`, `SetAutoFanStatus`, `SetNvThermalTarget`, `SetFixedFanSpeed`, `SetGPUFanDuty`, `SetFanModeNotify` |
| CPU (mW) | `SetApuParameter1/2/3` = fPPT / sPPT / SPL, según el perfil GA63VH |
| Carga | `SetChargePolicy(0)` = normal; `SetChargePolicy(4)` + `SetChargeStop(n)` = límite al n % |

Vatios de la CPU por modo (fPPT/sPPT/SPL; con la dGPU encendida, entre paréntesis):

- Silencioso: 65/65/20 (65/45/20); con batería, 30/30/15.
- Equilibrado: 80/65/25; con batería, 54/54/20.
- Gaming y Turbo: 80/80/25 (80/65/25).

## Compilar

```powershell
.\build.ps1
```

Usa el `csc.exe` de .NET Framework 4, que ya viene con Windows.
