# Cambios

## 2.3.0

- **Paleta de colores**:
  - Color de acento a elegir en Ajustes: el de Windows u ocho sacados del logo (cian por defecto).
  - Cada modo de rendimiento tiene su color (Silencioso verde, Equilibrado azul, Gaming violeta, Turbo naranja, Personalizado rosa) en las tarjetas, la bandeja y el aviso en pantalla.
  - Temperaturas y batería con color de estado (verde, ámbar, rojo) y una barra de nivel; la de la batería marca el límite de carga.
- **Actualizaciones**: la app mira una vez al día si hay versión nueva en GitHub y se actualiza con un clic (descarga, se instala y se vuelve a abrir sola). Se puede desactivar en Ajustes.
- **Batería**: cuánto falta para llegar al límite de carga, gráfica de consumo y tarjetas más claras.
- **Teclado**: control de intensidad del color (de blanco a color puro), colores recientes y paleta ampliada.
- El aviso en pantalla muestra un icono con el color del modo y entra con una animación suave.
- Las gráficas y la curva de ventiladores se leen bien también en tema claro.
- La ventana se vuelve a abrir con el mismo tamaño y en el mismo sitio.
- «Acerca de» con el logo y enlaces a GitHub.

## 2.2.0

- **Logo nuevo**: un ventilador metálico con anillo RGB, renderizado en Blender (`tools/logo`). Se ve en el `.exe`, en la barra de título y en el README.
- Al importar ajustes se recuperan también los perfiles personalizados y el tema (antes se perdían).
- Si `settings.json` está dañado se guarda una copia (`settings.json.corrupto`) antes de volver a los valores por defecto. Ajustes con campos vacíos o perfiles sin identificador ya no tumban la app.
- Al cerrar sesión o apagar Windows la app libera la bandeja, los atajos y los temporizadores (antes podía quedar un icono fantasma).
- Si falla el arranque del hardware, la interfaz enseña el error en vez de quedarse en «Comprobando…».
- El interruptor de la gráfica vuelve a su sitio cuando no se puede cambiar (modo solo dGPU u operación en curso).
- El teclado reintenta el color o el efecto si el envío anterior falló.
- Exportar e importar ajustes avisan si no se puede escribir o leer el archivo.
- La frecuencia de refresco guardada se vuelve a mostrar tras recargar la lista de frecuencias.
- Arreglos menores de hilos (ajustes guardados desde dos hilos a la vez, perfiles editados mientras se aplicaban) y de procesos que no se liberaban.

## 2.1.2

- La ventana vuelve a abrirse al hacer doble clic cuando la app ya estaba en la bandeja (arrancada con Windows). Si la primera ventana creada era el aviso en pantalla o el panel de la bandeja, WPF la tomaba como principal y la app no conseguía mostrar la ventana grande.
- Si la app ya está abierta, el doble clic la muestra al momento sin pedir permisos de administrador.

## 2.1.1

- Las RPM de los ventiladores vuelven a verse: en el A16 3WH la BIOS las da tal cual y la app les daba la vuelta a los bytes, con lo que salían como «—».

## 2.1.0

- **Perfiles personalizados**: quinto modo, Personalizado, con tantos perfiles como quieras.
  - Vatios de la CPU (pico, sostenido y media a largo plazo).
  - Potencia de la gráfica (base o máxima) y límite de vatios de la RTX si el driver lo permite.
  - Ventiladores: automáticos, rápidos, al máximo o **curva propia**.
- **Editor de curva de ventiladores**: 8 puntos que se arrastran con el ratón o se mueven con las flechas, con la temperatura actual de la CPU marcada. Se puede volver a la curva de fábrica o leer la que tiene la BIOS.
- **Márgenes de seguridad** que no se pueden saltar:
  - CPU entre los vatios mínimo y máximo que usa GCC en este modelo.
  - Ventiladores al 25 % como mínimo y al 80 % a partir de 85 °C.
  - Gráfica dentro del rango del driver de NVIDIA, nunca por debajo de 30 W.
- El panel de la bandeja muestra los modos como iconos.

## 2.0.1

- La rueda del ratón vuelve a hacer scroll en todas las páginas (había dos `ScrollViewer` anidados y el de dentro se quedaba la rueda).
- Con la ventana grande o maximizada el contenido tiene un ancho máximo y el dibujo del teclado mantiene su proporción.
- El título del aviso de GCC ya se lee en el tema oscuro, y la tarjeta de brillo queda alineada con la vista previa del teclado.

## 2.0.0

- Nueva interfaz WPF con estilo de Windows 11 (Mica, tema claro/oscuro), navegación lateral y panel rápido en la bandeja.
- **Iluminación del teclado** (controlador ITE 8291, USB 0414:8105):
  - 13 efectos de hardware, cualquier color RGB, brillo, velocidad y dirección.
  - Perfiles guardados.
  - Color según el modo, la temperatura de la CPU o la batería.
  - Apagado con batería y apagado automático por inactividad.
  - En el primer arranque adopta la luz que ya tenía el teclado, sin cambiarla.
- Salud de la batería: capacidad y ciclos.
- Frecuencia de refresco automática según la corriente.
- Interruptores de la BIOS: Fn Lock, tecla Windows, LEDs, animación de arranque y carga USB.
- Atajos globales: `Ctrl+Alt+M` (modo), `Ctrl+Alt+G` (gráfica) y `Ctrl+Alt+K` (luz del teclado).
- Aviso en pantalla al cambiar de modo o de corriente.
- Gráficas de temperatura y consumo de los últimos 5 minutos.
- Exportar e importar ajustes; la configuración de la v1 se importa sola.
- Núcleo separado (`A16Control.Core`) con tests.

## 1.0.0

- App de bandeja WinForms: gráfica on/off y automática por corriente, cuatro modos de rendimiento, límite de carga, sensores, MUX y arranque con Windows.
