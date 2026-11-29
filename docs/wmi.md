# Interfaz WMI de la BIOS (GIGABYTE GAMING A16)

Investigado a partir de GIGABYTE Control Center 26.10 (`ucNotebook.dll`, `CPUOC.dll`, `CoreFrame.dll`) con `tools/ildump`.
Todo requiere permisos de administrador.

- Espacio de nombres `root\WMI`. Las clases `GB_WMIACPI_Get` y `GB_WMIACPI_Set` tienen una sola instancia.
- Casi todos los métodos usan un único parámetro `Data` (entrada en `Set*`, salida en `Get*`).

## Gráfica

| Acción | Llamada |
|---|---|
| Apagar la dGPU (modo Eco) | Desactivar `ACPI\NVDA0820\NPCF` (pnputil) → `SetNvPowerConfig(3)` → `pnputil /scan-devices` |
| Encender la dGPU | `SetNvPowerConfig(4)` (GCC reintenta 5 veces) → `pnputil /scan-devices` → reactivar NPCF |
| Potencia de la dGPU | `SetNvPowerConfig(0/1)` = baja/alta. Solo si `GetNvPowerConfig` devuelve 0 o 1 |
| MUX | `SetPEG2orSG2` / `GetPEG2orSG2`: 0 = híbrido (Optimus), 1 = solo dGPU. Requiere reiniciar |

Cuando la dGPU está apagada, el dispositivo `PCI\VEN_10DE…` (clase Display) desaparece de `Win32_PnPEntity`.
GCC cierra los programas que la usan (los lee de `nvidia-smi`) antes de apagarla. A16 Control pregunta antes.

## Modos (ventiladores)

Secuencias de `FanControl.SetFanQuiet / SetFanNormal / SetFanGaming / SetFanMax`:

| Modo | Llamadas |
|---|---|
| Silencioso | `SetFixedFanStatus 0`, `SetStepFanStatus 0`, `SetAutoFanStatus 0`, `SetNvThermalTarget 1`, `SetFanModeNotify 0` |
| Equilibrado | `SetFixedFanStatus 0`, `SetStepFanStatus 0`, `SetAutoFanStatus 0`, `SetNvThermalTarget 0`, `SetFanModeNotify 1` |
| Gaming | `SetFixedFanStatus 0`, `SetStepFanStatus 0`, `SetAutoFanStatus 1`, `SetNvThermalTarget 0`, `SetFanModeNotify 2` |
| Turbo | `SetAutoFanStatus 0`, `SetNvThermalTarget 0`, `SetFixedFanSpeed 229`, `SetGPUFanDuty 229`, `SetStepFanStatus 1`, `SetFixedFanStatus 1`, `SetFanModeNotify 3` |

GCC también envía `SetTppStatus`, pero solo a modelos con `bThermalTpp`, que no es el caso del A16. Con batería GCC no permite Gaming ni Turbo.

## Curva de ventiladores personalizada

Es el modo "Deep" de GCC (`FanControl.SetFanDeep` y `FanControlNb.worker_DoWork_WriteWmi`):

1. `SetFixedFanStatus 0`, `SetStepFanStatus 1`, `SetAutoFanStatus 0`, `SetNvThermalTarget 0`, `SetFanModeNotify 5`.
2. 15 llamadas `SetFanIndexValue(Index = 0..14, Temperture = °C, Value = % × 229 / 100)`, con 900 ms entre cada una.
   Los puntos que sobran repiten el último. Se leen con `GetFanIndexValue(Index)`, que devuelve `Temperture` y `Value`.

| Regla | Valor |
|---|---|
| Curva de fábrica (`defaultClicked`) | 40°/25 %, 53/35, 59/45, 65/55, 71/65, 77/75, 89/99 |
| Reglas del editor de GCC (`checkPointsRule`) | nunca menos del 25 %; primer punto ≤ 40 °C; temperaturas ≤ 100 °C; temperatura y % crecientes |
| Regla añadida por A16 Control | a partir de 85 °C, al menos el 80 % |

## Márgenes de los perfiles personalizados

Los vatios de la CPU van de lo mínimo a lo máximo que usa GCC en este modelo (tabla de abajo).

| Parámetro | Rango | Condición |
|---|---|---|
| fPPT | 30–80 W | |
| sPPT | 30–80 W | como mucho el fPPT; 65 W con la dGPU encendida |
| SPL | 15–25 W | como mucho el sPPT |

Para la gráfica:
- `SetNvPowerConfig(0/1)`: potencia base o máxima.
- Opcionalmente, `nvidia-smi -pl` dentro del rango que da el driver, nunca por debajo de 30 W. En el A16 3WH el driver indica 50 W por defecto, 85 W de máximo y 5 W de mínimo. Muchos portátiles no permiten cambiar este límite; la app lo detecta.

## Vatios de la CPU (APU AMD)

Se escriben con `SetApuParameter1/2/3`, que son fPPT, sPPT y SPL en mW. El perfil es el recurso `CPUOC.Resource.GA63VH.xml`;
el SKU `GA63WH` se traduce a `GA63VH` en `ModelProcess.TransitionMerge`.
La columna *single* es con la dGPU apagada y la *double*, con la dGPU encendida.

| Clave | Modo | single (f/s/SPL W) | double (f/s/SPL W) |
|---|---|---|---|
| `eco0` | Silencioso enchufado | 65/65/20 | 65/45/20 |
| `eco1` | Silencioso con batería | 30/30/15 | 30/30/15 |
| `normal0` | Equilibrado enchufado | 80/65/25 | 80/65/25 |
| `normal1` | Equilibrado con batería | 54/54/20 | 54/54/20 |
| `power` | Gaming | 80/80/25 | 80/65/25 |
| `turbo` | Turbo | 80/80/25 | 80/65/25 |

## Batería

| Acción | Llamada |
|---|---|
| Carga normal | `SetChargePolicy(0)` |
| Límite al n % | `SetChargePolicy(4)` + `SetChargeStop(n)` |
| Leer | `GetChargePolicy`, `GetChargeStop` |

## Sensores

| Valor | Llamada |
|---|---|
| Temperatura de la CPU (°C) | `getCpuTemp` |
| Temperatura de la GPU (°C) | `getGpuTemp1` |
| RPM de los ventiladores | `getRpm1` (CPU) y `getRpm2` (GPU). En el A16 3WH vienen tal cual (lectura real: 2439 y 2752); GCC prevé otros modelos con los dos bytes intercambiados (`GccWmiTool.GetBytesInt16`) |
| % de los ventiladores | `GetCPUFanDuty` y `GetGPUFanDuty` (lectura real: 31 y 35) |

## Interruptores (`CWMI` de GCC)

| Función | Lectura | Escritura |
|---|---|---|
| Fn Lock | `getFnKeyLockStatus` | `SetFnKeyLockStatus` |
| LED de encendido | `getPwrLightDisplay` | `SetPwrLightDisplay` |
| LED de batería | `getBatteryLightDisplay` | `SetBatteryLightDisplay` |
| LED de disco | `getHddLightDisplay` | `SetHddLightDisplay` |
| Animación de arranque | `getPostAnimate` | `SetPostAnimate` |
| Bloquear tecla Windows | `GetWinkeyBlocking` | `BlockWinkey` |
| Carga USB en suspensión | `GetSleepUSBCharge` | `SetSleepUSBCharge` |
| Carga USB en hibernación | `GetHibernationUSBCharge` | `SetHibernationUSBCharge` |

GCC arranca desde la tarea programada `GCC`. El servicio `GprocSrvc` es independiente.
