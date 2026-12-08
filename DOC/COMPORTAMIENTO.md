# Comportamiento del avatar

El avatar no es solo una cara del chat: tiene personalidad, ánimo y vida propia cuando nadie le habla.

## Fases

| Fase | Contenido | Estado |
|---|---|---|
| M1 | Personalidad ajustable, ánimo, emociones y mirada, pensamientos en reposo, bocadillo de cómic, ajustes | hecha |
| M2 | Animaciones creadas por la IA (clips de huesos y expresiones, biblioteca en disco) | pendiente |
| M3 | Conciencia del escritorio (ventanas, ratón, iconos) y acciones (abrir, escribir, minimizar, cerrar, travesuras) | pendiente |

## Personalidad (`Raven.Core/Behavior/Personality.cs`)

Seis rasgos de 0 a 1: juguetona, seria, genio, habladora, traviesa, amable, más unas notas libres. Hay presets
(equilibrada, juguetona, seria, gruñona, traviesa, amable) y todo es editable en Ajustes. Se pasa a la IA como texto
en cada pensamiento. Los rasgos también mueven la mecánica: lo aburrida que se pone, lo rápido que se pica y cuánto
habla (umbral de «ganas» para usar el bocadillo).

## Ánimo (`Mood.cs`)

Valencia, activación, irritación y aburrimiento. Evoluciona con el tiempo (sin hablar con ella sube el aburrimiento; si
es de genio corto y se aburre mucho, se pica) y con lo que siente en cada pensamiento. Cuando no hay un pensamiento
reciente, la cara sigue el ánimo.

## Pensamientos (`ThoughtScheduler.cs`, `Raven.Ai/ThoughtEngine.cs`)

- Se pueden activar y desactivar (por defecto **desactivados**: cada pensamiento es una petición a la IA; con un
  conector que no es local se avisa de que gasta tokens).
- Espera entre pensamientos: mínimo y máximo en segundos. Se espera el mínimo más un aleatorio hasta el máximo,
  contado **desde que termina** el pensamiento anterior (lo que tarde la IA en pensar no cuenta).
- No piensa mientras el chat está ocupado ni mientras hay un bocadillo en pantalla.
- Cada pensamiento es una petición corta que devuelve un JSON (`thought`, `emotion`, `say`, `urge`, `remember`,
  `animation`), con una reparación si la respuesta no es válida. Si es `remember`, entra en el contexto como sección
  propia (como resumen si la conversación aún no tiene turno de usuario).
- Fallos: quedan anotados en el registro de pensamientos de los ajustes.

## Emoción y mirada (`EmotionPose.cs`, `Animator.cs`)

Emociones: neutral, happy, playful, smug, surprised, thinking, bored, sad, annoyed, angry. Cada una es una pose
(expresiones VRM, inclinación y ladeo de la cabeza, sesgo de la mirada, cuánto vaga y cuánto sigue al ratón). Las
transiciones se suavizan. La mirada reparte el giro entre ojos, cabeza y cuello; sigue al cursor (se puede apagar).
En VRM 0.x (raíz girada) los ejes X y Z de los huesos van invertidos y el animador lo compensa.

## Bocadillo (`SpeechBubble.cs`)

Ventana en capas propia con forma de bocadillo (rectángulo redondeado con cola, suavizado por supermuestreo) y texto
GDI. Clic: abre el chat y añade su frase al contexto. Si nadie lo toca y ella está picada o aburrida y tenía muchas
ganas de hablar, entra directamente en la ventana de chat.

## Prudencia prevista para M3 (no implementado)

- Cerrar solo con `WM_CLOSE`, nunca matar procesos; nunca sobre ventanas con aspecto de trabajo sin guardar (`*`, `●`,
  «Sin título») ni con horas de actividad de teclado en primer plano.
- Preferir travesuras reversibles (mover o minimizar una ventana, bocadillos falsos, esconder el cursor).
- Cuatro niveles de permiso (observar, señalar, interactuar, travesuras), desactivados por defecto; cerrar, el último y apagado.

## Guiones (M1.5: `Raven.Core/Behavior/Script`)

Para no llamar a la IA a cada gesto, la IA puede escribir un **guion**: un lenguaje de líneas diminuto que el programa
ejecuta solo, sin red. Sin variables, bucles ni expresiones: lo único que puede hacer es lo que expone el personaje, así
que el aislamiento lo da el propio lenguaje (y es compatible con AOT: no hay intérprete de otro lenguaje).

```
now:                                   # se ejecuta al cargarlo (soliloquio)
  say "Qué silencio..."
  wait 8s
  ask "¿Guardo la nota?" "Sí" "No" custom
  say "Entendido: {answer}"
on cursor_near 150 cooldown 30s:       # también: cursor_far, clicked, user_spoke, idle 90s, every 60s
  emotion surprised
  say "¡Eh!"
```

- Acciones: `say`, `emotion`, `play` (reservada para M2), `wait`, `ask` (botones; `custom` añade «otra respuesta» que
  abre el chat), `ask_ai` (una petición a la IA: máx. 6 por hora), `remember` (entra en el contexto) y
  `delay_thoughts` (alarga la espera hasta el próximo pensamiento).
- **Tolerante**: cercas de código, comillas de varios tipos, mayúsculas, dos puntos opcionales. Una línea o cabecera
  que no entiende se anota y se salta; el resto del guion vale.
- **Topes que el guion no puede superar** (`ScriptLimits`): 20 reglas, 12 pasos por bloque, 160 caracteres por texto,
  espera máxima de 60 s por `wait`, enfriamiento mínimo de 5 s por regla, `every` mínimo de 10 s, 3 s entre dos
  frases, 3 secuencias a la vez y 3 min de espera a una pregunta.
- **Retrasar pensamientos solo suma** (`ThoughtScheduler.Postpone`): un valor negativo o cero no hace nada, con tope de
  10 min, y la cadencia mínima configurada nunca baja.
- Los pensamientos pueden devolver un campo `script` (texto o lista de líneas) que sustituye al anterior; se guarda en
  los ajustes y se puede editar a mano en el diálogo de Ajustes.
- Los pensamientos corren aparte: mientras la IA tarda, el guion, los botones y la cara siguen funcionando.

### Botones de opciones

`ask` muestra los botones en el bocadillo. Pulsar uno guarda la pregunta y la respuesta en el contexto (la pregunta como
sección del avatar, o como resumen si la conversación aún no tiene turno de usuario) y la respuesta queda en `{answer}`.
«Otra respuesta…» abre el chat con la pregunta puesta. Con clic derecho o al caducar no se responde.
Pendiente: los mismos botones dentro de la ventana de chat.
