# Cambios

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
