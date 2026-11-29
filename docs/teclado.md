# Iluminación del teclado del GIGABYTE GAMING A16 (3WH)

Investigado a partir de GIGABYTE Control Center 26.10 (`KeyboardModel2023.dll`, clase `IteKeyBoard`)
y comprobado leyendo el teclado real. Es el protocolo del controlador **ITE 8291**, con checksum.

## Dispositivo

USB `VID_0414 & PID_8105`. GCC lo trata como RGB por zonas, familia "Master18".

| Interfaz | Usage page | Para qué |
|---|---|---|
| `MI_00`, `MI_02&COL04` | 0x0001 / 0x06 | Teclado normal |
| **`MI_03`** | **0xFF01 / 0x01** | **Control de la iluminación**: *feature report* de 9 bytes y escritura de 65 bytes |
| `MI_04` | 0x0059 / 0x01 | LampArray ("Iluminación dinámica" de Windows) |
| `MI_01` | 0xFF00 | Datos de 65 bytes (macros) |

LampArray informa `LampCount = 1`, 255 niveles por canal y `Kind = 6`. Es decir, el teclado se ilumina como
**un solo bloque RGB**, no por tecla.

## Formato de los comandos

*Feature report* de 9 bytes, sin permisos de administrador:

```
[0]   0x00                      ID del report
[1]   comando
[2-7] parámetros
[8]   checksum = 0xFF - ((b1 + ... + b7) & 0xFF)
```

Los comandos de lectura (`0x8x`) se envían con `HidD_SetFeature` y la respuesta se lee con `HidD_GetFeature`.

| Comando | Bytes 2–7 | Notas |
|---|---|---|
| `0x08` efecto | `guardar, tipo, velocidad, brillo, color, dirección` | `guardar` = 2 (GCC), 0 = vista previa |
| `0x08` zona | `zona, R, G, B, brillo` | `SetZoneColors` de GCC |
| `0x88` leer efecto | `[zona]` | Respuesta: `00 88 guardar tipo velocidad brillo color dirección` |
| `0x09` modo | `estándar o gaming` | |
| `0x89` leer modo | | Respuesta: `00 89 modo ...` |
| `0x0A` apagado automático de la luz | `encendido/apagado` | "Backlight one minute mode" |
| `0x14` color de la paleta | `0, índice (1-7), R, G, B` | Redefine el color de la posición de la paleta |
| `0x12` matriz por tecla | `0, perfil, 8, 0` | Seguido de 8 escrituras de 65 bytes (128 × `[0,R,G,B]`). No aplica a este teclado de una zona |
| `0x80` | | Versión del firmware (`0C DB` en el A16 3WH) |

### Valores

- **Brillo**: 0 a 50. GCC usa el porcentaje dividido entre 2. 0 = apagado.
- **Velocidad**: 1 a 11, de más rápida a más lenta (GCC: `11 - porcentaje/10`).
- **Color**: 1 rojo, 2 verde, 3 amarillo, 4 azul, 5 naranja, 6 morado, 7 blanco. `0x14` cambia cualquiera de ellos por un RGB libre.
- **Tipo** (`FusionLightService.ConvertTypeString`):

| Tipo | Efecto |
|---|---|
| 1 | static (estático) |
| 2 | breathing (respiración) |
| 3 | wave (ola) |
| 4 | fade on keypress (fundido al pulsar) |
| 5 | marquee (marquesina) |
| 6 | ripple (onda) |
| 7 | flash on keypress (destello al pulsar) |
| 8 | neon (neón) |
| 9 | rainbow marquee (marquesina arcoíris) |
| 10 | raindrop (gotas de lluvia) |
| 11 | circle marquee (marquesina circular) |
| 12 | hedge |
| 13 | rotate (rotación) |
| 51–55 | custom1–5 (perfiles por tecla en firmware) |

Lectura real con el efecto de fábrica: `00-88-00-03-06-32-01-00-00`, que corresponde a ola, velocidad 6, brillo 50, color 1 y dirección 0.

## Conflicto con "Iluminación dinámica" de Windows

Windows expone `MI_04` como LampArray. Si en **Configuración > Personalización > Iluminación dinámica** está activa la opción
de usar iluminación dinámica en los dispositivos, Windows puede pisar el efecto de hardware.
