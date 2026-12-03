<p align="center"><img src="docs/img/logo.png" width="160" alt="Logo de A16 Control"></p>

# A16 Control

**Alternativa ligera y no oficial a GIGABYTE Control Center** para el portátil **GIGABYTE GAMING A16 (3WH / 3VH / 3TH)**.
Controla la gráfica NVIDIA, los modos de rendimiento, la iluminación del teclado, la batería y la pantalla desde una app
rápida de Windows 11 que vive en la bandeja del sistema.

> 🇬🇧 *Unofficial, lightweight replacement for GIGABYTE Control Center on the GIGABYTE GAMING A16 laptop:
> real dGPU power-off (auto on battery), performance modes, keyboard RGB (ITE 8291), charge limit, refresh rate.
> Spanish UI. See [docs/wmi.md](docs/wmi.md) and [docs/teclado.md](docs/teclado.md) for the reverse-engineered protocols.*

![Inicio](docs/img/inicio.png)

## Funciones

| | |
|---|---|
| **Gráfica NVIDIA** | Apagado real de la RTX con un clic: desaparece de Windows y deja de gastar. **Automática**: se apaga al desenchufar y se enciende al enchufar. Si un programa la está usando, nunca lo cierra sin preguntar. Cambio de MUX (híbrido / solo dGPU). |
| **Rendimiento** | Silencioso, Equilibrado, Gaming y Turbo, con un modo para enchufado y otro para batería. Cada modo ajusta los ventiladores, los vatios de la CPU (los de fábrica de GCC) y el modo de energía de Windows. |
| **Perfiles personalizados** | Vatios de la CPU, potencia de la gráfica y **curva de ventiladores** editable con el ratón. Hay márgenes de seguridad que no se pueden saltar: CPU de 30 a 80 W, ventiladores al 25 % como mínimo y al 80 % a partir de 85 °C. Ver [docs/wmi.md](docs/wmi.md). |
| **Teclado** | 13 efectos de hardware (estático, respiración, ola, neón, arcoíris, onda, lluvia…), cualquier color RGB, brillo, velocidad, dirección y perfiles guardados. Además, el color puede ir **según el modo**, **la temperatura de la CPU** o **la batería**. Puede apagarse al desenchufar. |
| **Batería** | Límite de carga (60–100 %), salud, capacidad y ciclos. |
| **Pantalla** | 165 Hz enchufado y 60 Hz con batería, automático. |
| **Sistema** | Fn Lock, bloqueo de la tecla Windows, LEDs, animación de arranque, carga USB en suspensión… (solo los que la BIOS admite). |
| **Extras** | Panel rápido en la bandeja, aviso en pantalla al cambiar, atajos globales (`Ctrl+Alt+M/G/K`), gráficas de temperatura y consumo, exportar e importar ajustes, diagnóstico. |

<p>
  <img src="docs/img/teclado.png" width="49%" alt="Teclado" />
  <img src="docs/img/rendimiento.png" width="49%" alt="Rendimiento" />
</p>
<p>
  <img src="docs/img/grafica.png" width="49%" alt="Gráfica" />
  <img src="docs/img/bandeja.png" width="25%" alt="Panel de la bandeja" />
</p>

## Instalación

1. Descarga `A16Control.exe` de la [última versión](../../releases/latest). Es un solo archivo y no hace falta instalar nada.
2. Ábrelo y acepta el aviso de administrador (lo necesita para hablar con la BIOS).
3. Si GIGABYTE Control Center está abierto, pulsa **Desactivar GCC** para que no se pisen los ajustes. No se borra nada.
4. En **Sistema**, activa **Arrancar con Windows**: se abre en la bandeja sin aviso de UAC y también funciona con batería.

Configuración y registro: `%APPDATA%\A16Control\` (`settings.json`, `registro.txt`).

## Preguntas frecuentes

**¿Es seguro?** Usa exactamente las mismas órdenes de la BIOS que GIGABYTE Control Center 26.x, sacadas de su propio código,
con los mismos valores para este modelo. Los vatios de la CPU solo se aplican si el SKU es `GA63*` (perfil verificado). Aun así, úsalo bajo tu responsabilidad.

**¿Funciona en otros portátiles de Gigabyte?** Probablemente en parte (AORUS y AERO usan la misma interfaz WMI), pero solo está probado en el A16 3WH.
En otros modelos no se tocan los vatios de la CPU. Si lo pruebas, abre un *issue* con el informe de **Ajustes › Diagnóstico**.

**El teclado no cambia de color.** Desactiva *Configuración › Personalización › Iluminación dinámica › Usar Iluminación dinámica en mis dispositivos*.

**¿Por qué no deja apagar la gráfica?** Puede ser que haya un monitor conectado a un puerto que va por la NVIDIA, que esté en modo «solo dGPU» o que un programa la esté usando (la página **Gráfica** dice cuál).

## Compilar

Requisitos: Windows 10/11 x64 y el [SDK de .NET 10](https://dotnet.microsoft.com/download).

```powershell
.\build.ps1          # tests + dist\A16Control.exe
.\build.ps1 -Shots   # además regenera las capturas
```

| Carpeta | Contenido |
|---|---|
| `src/A16Control.Core` | Hardware: WMI de la BIOS, GPU, modos, batería, teclado ITE, pantalla, lógica de la app (sin UI) |
| `src/A16Control.App` | Interfaz WPF con [WPF-UI](https://github.com/lepoco/wpfui) |
| `tests/A16Control.Tests` | Tests con una BIOS, un sistema y un teclado simulados |
| `docs/` | Protocolos documentados: [WMI de la BIOS](docs/wmi.md) y [teclado ITE](docs/teclado.md) |
| `legacy/v1` | Primera versión (WinForms, .NET Framework) |
| `tools/ildump` | Desensamblador de IL que se usó para estudiar GCC |

## Aviso legal

Proyecto **no oficial**, sin ninguna relación con GIGABYTE Technology. «GIGABYTE», «AORUS» y «GIGABYTE Control Center» son marcas de sus propietarios.
No se incluye ni se redistribuye código ni archivos de GIGABYTE. Se distribuye bajo licencia [MIT](LICENSE) **sin garantía**.
