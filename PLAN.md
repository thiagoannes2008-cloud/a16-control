# A16 Control v2: plan de trabajo

## Estado a 29/11/2026

**Hecho (v2.0.0):**
- Preparación (§1).
- Núcleo con 41 tests (§2).
- Teclado (§3): efectos, color RGB, brillo, velocidad, dirección, perfiles, color por modo, temperatura o batería, apagado con batería y por inactividad, adopción de la luz actual en el primer arranque.
- Interfaz WPF-UI con las 8 páginas y el panel de la bandeja (§6).
- De la paridad con GCC (§4): batería (salud y ciclos), refresco automático, Fn Lock, tecla Windows, LEDs, animación de arranque, carga USB y procesos que usan la dGPU.
- Mejoras (§5): OSD, atajos globales, gráficas de 5 minutos y exportar/importar.
- README, `docs/wmi.md`, `docs/teclado.md`, licencia MIT, CHANGELOG y GitHub Actions (§8).

**Pendiente:**
- [ ] Probar en el portátil real con permisos de administrador (lista de `docs/pruebas.md`, por escribir).
- [ ] Confirmar con el teclado delante que `0x14` (color de la paleta) cambia el color como se espera.
- [ ] Curva de ventilador personalizada con editor gráfico y velocidad fija (§4).
- [ ] Perfiles por aplicación (Turbo al abrir un juego), comprobar actualizaciones en GitHub y asistente de primer arranque (§5).
- [ ] Inglés (`.resx`).
- [ ] `gh auth login` (Thiago), crear el repo y publicar la release `v2.0.0`.
- [ ] Macros y teclas programables (`MacroCenter`): al final, es grande.

Objetivo: sustituir por completo a GIGABYTE Control Center (GCC) en el **GAMING A16 3WH** (SKU `GA63WH`, BIOS FB07),
con todo lo que hacía GCC, mejor interfaz, iluminación del teclado y publicación en GitHub.

Estado de partida (v1, ya funciona en el portátil): app de bandeja en C# 5 / WinForms (`src/`), con
gráfica on/off y automática por corriente, 4 modos de rendimiento por enchufado/batería, límite de carga,
sensores, MUX en diagnóstico y arranque con Windows por tarea programada.

---

## 0. Decisiones (con la opción recomendada)

| Tema | Recomendación | Por qué |
|---|---|---|
| Tecnología | **.NET 10 (LTS) + WPF + [WPF-UI](https://github.com/lepoco/wpfui)** (Fluent, Mica, modo claro/oscuro), MVVM con CommunityToolkit.Mvvm | Aspecto nativo de Windows 11, mucho más fácil de mantener que WinForms dibujado a mano; da acceso a las API WinRT (`Windows.Devices.Lights.LampArray`) con el TFM `net10.0-windows10.0.22621.0` |
| Distribución | Un solo `.exe` *self-contained* (unos 70 MB) más una versión pequeña que depende del runtime | Quien lo descargue de GitHub no tiene que instalar nada |
| Estructura | `A16Control.Core` (hardware, sin UI), `A16Control.App` (WPF), `A16Control.Tests` | Separar el hardware permite probar la lógica sin tocar la BIOS |
| Idiomas | Español e inglés (recursos `.resx`) | Para publicar en GitHub |
| Licencia | MIT | |
| Nombre del repo | `a16-control` (público) | Hay que confirmarlo con Thiago |
| v1 | Conservarla en una rama/etiqueta `v1-winforms` | Para volver atrás si algo falla |

Lo que tiene que hacer Thiago (yo no puedo):
- `gh auth login` (inicio de sesión interactivo en GitHub).
- Aceptar los avisos de administrador (UAC) y los de `winget` al instalar el SDK de .NET.
- Hacer las pruebas físicas: desenchufar el cargador, mirar el teclado, etc.

---

## 1. Preparación

- [ ] Instalar el SDK de .NET 10: `winget install Microsoft.DotNet.SDK.10`.
- [ ] `git init`, `.gitignore` (bin/, obj/, dist/, *.user), primer commit con la v1 y etiqueta `v1-winforms`.
- [ ] Crear la solución `A16Control.sln` con los tres proyectos.
- [ ] Mover `tools/ildump` (desensamblador de IL para estudiar GCC) a `tools/` como proyecto de consola.
  **Nunca** se suben al repo DLL ni código de Gigabyte, solo nuestras notas.

## 2. Núcleo de hardware (`A16Control.Core`)

- [ ] Portar `Hardware.cs` (v1) a C# moderno: `GbWmi` (Get/Set con tipos CIM), `GpuService`, `PerfService`,
      `BatteryService`, `SensorService`, `StartupService` y `WinPower`.
- [ ] Un único hilo o cola para la WMI, con *timeouts* y reintentos, y que los fallos nunca tumben la app.
- [ ] **Seguridad**:
  - Lista blanca de modelos: el perfil de CPU solo se aplica si el SKU es `GA63*`. En otros modelos, modo solo lectura.
  - Modo "simulación" (`--dry-run`) que registra lo que mandaría a la BIOS sin enviarlo.
  - Después de cada `Set`, leer con su `Get` cuando exista y registrar las diferencias.
- [ ] Documentar en `docs/wmi.md` todas las llamadas ya descubiertas (las tablas del README v1 y las de abajo).
- [ ] Tests unitarios con una `IGbWmi` simulada: secuencias por modo, vatios por modo, lógica automática de la GPU.

## 3. Iluminación del teclado (la parte nueva más difícil)

Datos conocidos: el teclado es USB HID `VID_0414 & PID_8105`, interfaces MI_00 a MI_04. GCC lo controla desde
`KeyboardDomainLogic2023.dll` (`FusionController`, `FusionLightService`, `RgbHelper`, `Win32Hid`) y desde
`ucNotebook.dll` (`RgbPage`: `ConfigureIteChipSet`, `ConfigureZoneRgb`, `ConfigureNonZoneRgb`, `Configure8100/8102`...).
Además figura en "Iluminación dinámica" de Windows. Hay disposiciones por tecla (`AdvancedFormatCustomKb_us/uk/jp`, `..._uscopilot`).

- [ ] **Investigación A, protocolo nativo**: con `ildump`, sacar de `FusionLightService`/`RgbHelper` los informes HID
      (feature reports) para el modo, el color, el brillo, la velocidad y la dirección, y para el color por tecla o por zona.
      Hay que averiguar si el `8105` es RGB por tecla, de 4 zonas o de un solo color.
- [ ] **Investigación B, Dynamic Lighting**: probar `LampArray` (`Windows.Devices.Lights`) desde .NET 10:
      número de LEDs, posiciones y si una app sin empaquetar puede controlarla en segundo plano.
- [ ] Decidir cuál usar. Lo probable es combinarlas:
      - Efectos de hardware (estático, respiración, ola, ciclo de color, reactivo...) por protocolo nativo:
        se guardan en el teclado y funcionan aunque la app esté cerrada.
      - Efectos de software (por tecla, reactivos a la temperatura de la CPU, a la música, indicador de batería o
        de modo) por LampArray o por protocolo, solo con la app abierta.
- [ ] Gestionar el conflicto con "Iluminación dinámica" de Windows, igual que GCC (`setDynamicLight...`): avisar y ofrecer desactivarla.
- [ ] Interfaz: vista previa del teclado dibujada con la disposición real (ES/US, con tecla Copilot si la tiene),
      selector de efecto, color (rueda + colores guardados), brillo, velocidad, dirección y perfiles con nombre.
      En el modo por tecla: pintar teclas con el ratón.
- [ ] Extras: apagar la luz con batería o tras X minutos sin usar el teclado (GCC: `KbPowerSaver`, `setKeyboardAutoPowerSavingMode`),
      color distinto según el modo de rendimiento y efecto de aviso al enchufar o desenchufar.
- [ ] Fallback mínimo: brillo y encendido o apagado por WMI (`SetKeyBoardBackLight` / `getKBSetting`, ya vistos en GCC).

## 4. Paridad con GCC (todo lo que tenía)

Sacado de los métodos de `GeneralVD`, `AiCenter`, `FanControlNb`, `RgbPage` y `PerformanceVD` de GCC. Marca: ✅ hecho en v1, 🔧 por hacer, ❓ por investigar.

**Rendimiento y ventiladores**
- ✅ Modos Silencioso / Equilibrado / Gaming / Turbo (ventiladores + vatios de la APU + modo de energía de Windows).
- 🔧 Velocidad fija de ventilador (`SetFixedFanStatus` + `SetFixedFanSpeed` / `SetGPUFanDuty`).
- 🔧 **Curva de ventilador personalizada** (GCC "Deep fan": `SetStepFanStatus` + `SetFanIndexValue` / `SetFan2..4IndexValue`, hasta 15 puntos;
     también `SetDeepFan` de 5 puntos), con editor gráfico arrastrable.
- ❓ Ajuste manual de vatios de la CPU (sPPT/fPPT/SPL) con límites seguros, solo en modo "avanzado".

**Gráfica**
- ✅ Eco (apagada), Estándar (híbrido), solo dGPU (MUX) y automática por corriente.
- 🔧 Lista de programas que usan la dGPU, con botón para cerrarlos.
- 🔧 Accesos directos: Panel de control de NVIDIA y Display output.

**Batería**
- ✅ Límite de carga.
- 🔧 Salud de la batería (`GetBatteryHealth`), ciclos (`getBattCyc`), capacidad de diseño frente a capacidad actual y temperatura.
- 🔧 Carga por USB en suspensión e hibernación (`SetSleepUSBCharge`, `SetHibernationUSBCharge`).

**Pantalla**
- 🔧 Frecuencia de refresco (GCC `PanelRate`): 165 Hz enchufado y 60 Hz con batería, automático.
- ❓ Brillo, luz nocturna, filtro de luz azul o cuidado de la vista (GCC `NightLight`, `LowBlueLight`, `EyeCare`).

**Sistema y luces**
- 🔧 Fn Lock (`SetFnKeyLockStatus`), bloquear la tecla Windows (`BlockWinkey`) y el touchpad (`SetTouchPad`).
- 🔧 LED de encendido, de batería y de disco (`SetPwrLightDisplay`, `SetBatteryLightDisplay`, `SetHddLightDisplay`) y animación de arranque (`SetPostAnimate`).
- 🔧 Wi-Fi, Bluetooth, micrófono y cámara (`SetWiFi`, `SetBluetooth`, `WMISetMuteStatus`, `SetCamera`), solo si el modelo los admite.
- ❓ Macros y teclas programables (`MacroCenter`, `KeyboardTool`). Va al final: es grande.
- ⛔ No se replica: actualizador de drivers de Gigabyte, Recovery, módulos de IA (Stable Diffusion, AI Nexus nube) ni cfosSpeed.
     Se deja un enlace a la web de soporte de Gigabyte.

## 5. Mejoras sobre GCC

- Arranque instantáneo y poco consumo de RAM y CPU; los sensores se leen solo con el panel abierto.
- Panel rápido en la bandeja (como la v1) **más** una ventana completa con navegación lateral.
- **Perfiles por aplicación**: Turbo y gráfica encendida al abrir un juego (Steam, Riot, Epic...); al cerrarlo, vuelve al modo anterior.
- **Atajos de teclado globales**: cambiar de modo, encender o apagar la gráfica y apagar la luz del teclado.
- **OSD** discreto al cambiar de modo o de corriente (como la notificación de volumen de Windows).
- **Gráficas en vivo** de temperatura, RPM y vatios de los últimos 10 minutos.
- **Estimación de batería**: tiempo restante con el consumo actual y comparación de modos.
- Exportar e importar la configuración, y restablecer a valores de fábrica (lo que hace GCC por defecto).
- **Actualizaciones** comprobando la última *release* en GitHub.
- Pantalla de diagnóstico mejorada: todos los `Get` de la BIOS, el registro y un botón para copiar el informe y abrir un *issue*.
- Primer arranque guiado: detecta GCC, ofrece desactivarlo, activa el inicio con Windows y explica el modo automático de la gráfica.

## 6. Interfaz (WPF-UI)

- Ventana con barra lateral: **Inicio** (resumen y sensores), **Rendimiento** (modos y curva), **Gráfica**, **Teclado**,
  **Batería**, **Pantalla**, **Sistema** y **Ajustes**.
- Fondo Mica y tema claro/oscuro que sigue a Windows, color de acento por modo y animaciones suaves.
- La ventana se adapta al tamaño y al DPI (125 %, 150 %) y se puede usar con teclado y lector de pantalla.
- Antes de programar, maqueta de las pantallas con el skill `frontend-design` y revisión de usabilidad con `design:design-critique`.
- Icono propio (`.ico` de varios tamaños) para el exe y la bandeja.

## 7. Calidad y pruebas

- [ ] Tests unitarios del núcleo (WMI simulada).
- [ ] Lista de pruebas en el portátil real (`docs/pruebas.md`): cada función con el resultado esperado y la lectura de comprobación por `Get`.
      Incluye enchufar y desenchufar, suspender y reanudar, reiniciar, monitor externo por HDMI y juego abierto al desenchufar.
- [ ] Registro rotativo y captura de excepciones no controladas.
- [ ] Probar con GCC desinstalado: la WMI es de la BIOS y debería seguir funcionando.

## 8. GitHub

- [ ] `gh auth login` (Thiago) y crear el repo `a16-control`.
- [ ] README en español e inglés con capturas, funciones, instalación, preguntas frecuentes y **aviso legal**: proyecto no oficial,
      sin relación con GIGABYTE, se usa bajo tu responsabilidad, solo probado en el GAMING A16 3WH. No usar logotipos ni marca de Gigabyte.
- [ ] `docs/wmi.md` y `docs/teclado.md` con el protocolo documentado (es lo que más valor tiene para otros dueños de A16 y A18).
- [ ] GitHub Actions: compilar y ejecutar tests en cada *push*; al crear una etiqueta `v*`, publicar la *release* con el exe.
- [ ] Plantillas de *issue* (fallo con el informe de diagnóstico y petición de modelo nuevo).
- [ ] Licencia MIT y `CHANGELOG.md`.

## Orden de trabajo

1. Preparación (§1).
2. Núcleo portado y probado (§2).
3. Interfaz nueva con lo que ya hace la v1 (§6), y prueba en el portátil.
4. Teclado: investigación y luego implementación (§3).
5. Paridad con GCC (§4).
6. Mejoras (§5).
7. Pruebas (§7).
8. GitHub (§8). La subida inicial puede hacerse antes, tras el punto 3, y luego ir publicando versiones.

---

## Referencia rápida (lo ya descubierto en GCC 26.10)

- WMI: `root\WMI`, `GB_WMIACPI_Get` / `GB_WMIACPI_Set`, parámetro `Data`. Requiere administrador.
- dGPU: `SetNvPowerConfig` 3 = apagar, 4 = encender, 0/1 = potencia baja/alta (solo si `GetNvPowerConfig` devuelve 0/1).
  Antes de apagar se desactiva `ACPI\NVDA0820\NPCF`; después, `pnputil /scan-devices`.
  Encendida = existe `PCI\VEN_10DE*` con clase Display en `Win32_PnPEntity`.
- MUX: `SetPEG2orSG2` / `GetPEG2orSG2` (0 = híbrido, 1 = solo dGPU), requiere reinicio.
- Modos (GCC `FanControl.SetFan*`):
  - Silencioso: Fixed0, Step0, Auto0, NvThermalTarget1, FanModeNotify0.
  - Equilibrado: Fixed0, Step0, Auto0, NvThermalTarget0, FanModeNotify1.
  - Gaming: Fixed0, Step0, Auto1, NvThermalTarget0, FanModeNotify2.
  - Turbo: Auto0, NvThermalTarget0, FixedFanSpeed229, GPUFanDuty229, Step1, Fixed1, FanModeNotify3.
- APU: `SetApuParameter1/2/3` = fPPT/sPPT/SPL en mW (perfil `GA63VH` en `CPUOC.dll`, recurso embebido).
- Carga: `SetChargePolicy(0)` = normal; `SetChargePolicy(4)` + `SetChargeStop(n)` = límite.
- RPM: `getRpm1/2` con los bytes invertidos. Temperaturas: `getCpuTemp` y `getGpuTemp1` en °C.
- GCC no permite Gaming ni Turbo con batería.
- GCC arranca por la tarea programada `GCC`. `GprocSrvc` es un servicio aparte (teclas Fn) que conviene dejar.
- Herramienta: `tools/ildump/ildump.cs`. Uso: `ildump.exe <dll> "<carpetas de dependencias>" "<filtro>" [n]`
  (con `n`, filtra solo por nombre de método).
