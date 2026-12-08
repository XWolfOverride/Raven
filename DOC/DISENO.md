# Diseño de Raven

## Piezas
1. **Chat**: ventana WolfGlue con web (sesiones, mensajes, herramientas). Proveedor de IA por API configurable.
2. **Avatar**: `GlueSurfaceWindow` transparente, sin marco, siempre encima, sin botón en la barra de tareas.
   Se arrastra con el ratón; clic y menú contextual (micrófono, silenciar, ocultar, abrir chat).
3. **Renderizador VRM** (Vulkan, vía Raw3D).

## Formato de avatar: VRM (0.x y 1.0)
Es glTF 2.0 con extensiones: esqueleto humanoide estándar, expresiones (blendshapes: sonrisa, parpadeo, visemas
A/I/U/E/O), mirada, huesos de muelle (pelo, ropa) y material MToon (sombreado de dibujo). Es lo que se descarga de
los sitios de VTubers y de VRoid. Se descarta Live2D (SDK propietario). Animaciones: `.vrma` (VRM Animation) y poses
propias (reposo, hablar, pensar).
Orden: cargador glTF/GLB → malla con huesos y morph targets → MToon básico → expresiones y parpadeo → spring bones
→ animaciones → visemas (cuando haya audio/micrófono).

## Alfa
Dibujo fuera de pantalla con alfa premultiplicado → copia → `UpdateLayeredWindow`. Los clics atraviesan los
píxeles transparentes sin código extra. Detalle en `WolfGlue/DOC/VENTANAS-ACELERADAS.md`.

## Orden de trabajo
1. WolfGlue: `GlueSurfaceWindow` opaca, luego transparente.
2. Raw3D: Vulkan fuera de pantalla + presentación (base común reutilizable).
3. Raven: esqueleto con chat; avatar con un triángulo transparente; cargador VRM.
4. Después: micrófono, visemas, OpenGL.

## Ventanas y ciclo de vida

- El **avatar** es el lanzador y el representante: nunca contiene la conversación. Su menú (clic derecho o clic) abre
  el chat, silencia/activa el micrófono (más adelante), oculta el avatar y sale.
- La **conversación es una ventana WolfGlue normal** (webview, con marco y barra de título) en la misma `GlueApp`
  que el avatar. Se puede abrir, cerrar y reabrir sin tocar el avatar; puede haber varias (una por sesión).
- Ciclo de vida: `GlueQuitMode.Explicit` (la app sale con «Salir» del menú del avatar o de la bandeja), no
  `MainWindowClosed`: cerrar el chat no debe matar al avatar.
- Si el avatar no puede mostrarse (sin Vulkan, Wayland sin posición, usuario que lo oculta), el icono de bandeja
  (`app.Native.Tray`, ya existe) abre el chat igualmente: Raven funciona sin avatar.
- Chat y avatar se hablan por C# dentro del proceso (eventos): el chat avisa de «pensando / hablando / listo» y
  el avatar cambia de expresión y animación.
