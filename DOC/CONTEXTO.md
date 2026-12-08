# Gestión inteligente del contexto

Objetivo: que la IA misma mantenga corto y limpio el contexto que el cliente reenvía en cada petición (con IA local
o con el estándar OpenAI el servidor no recuerda nada). Caso típico: una digresión (p. ej. una duda legal) en medio
de un proyecto; al volver al tema solo hacen falta **las conclusiones**, no toda la discusión.

## Secciones identificables

El contexto es una lista de **secciones** con id propio, estable y creciente (`#1`, `#2`…; un id nunca se reutiliza ni
se renumera tras un cambio, para que las órdenes de la IA no apunten a otra cosa).

| Campo | Significado |
|---|---|
| `id` | Número único de la sesión |
| `role` | `user`, `assistant`, `summary` (creada por una orden de contexto) |
| `topic` | Etiqueta opcional del hilo (`proyecto`, `duda-legal`) |
| `text` | Lo que ve el modelo |
| `state` | `active` (se envía), `replaced` (sustituida; no se envía, se conserva), `dropped` (idem) |
| `replacedBy` / `replaces` | Enlaces entre secciones sustituidas y sus resúmenes |
| `pinned` | El usuario (o la IA) la protege: nunca se toca |

Al enviar, cada sección activa lleva su id a la vista del modelo (`[#14 user] …`, `[#15 assistant] …`) y el prompt de
sistema explica el formato y las órdenes. Las secciones `replaced`/`dropped` **no se envían, pero se guardan**: la
interfaz las muestra plegadas y el usuario puede restaurarlas.

## Órdenes de contexto (metadatos de la respuesta)

La respuesta de la IA tiene dos partes: **el texto para el usuario** y **las órdenes**. Las órdenes son JSON:

```json
{ "context": [
  { "op": "replace", "ids": [31,32,33,34,35,36], "with": [
      { "role": "summary", "topic": "duda-legal", "text": "Conclusión: publicar bajo MIT es viable si ..." } ] },
  { "op": "rewrite", "id": 12, "text": "Versión más corta de la sección 12 ..." },
  { "op": "drop", "ids": [40] },
  { "op": "pin", "ids": [3] }
] }
```

- `replace`: 1..n secciones (contiguas o no) por 1..n secciones nuevas. Es la orden principal.
- `rewrite`: reescribir una sección (simplificarla) conservando su id.
- `drop`: retirar sin sustituir (ruido, intentos fallidos).
- `pin` / `unpin`.
- Opcional, más cómodo para la digresión: `push_topic("duda-legal")` al desviarse y `pop_topic(conclusion)` al volver;
  el cliente sustituye solo todo lo etiquetado por la conclusión.

### Cómo viaja (por conector)

1. **Preferido: herramienta `context`** (tool use). Es la misma maquinaria que usa `hazme` (`ToolSpec`, `ToolCall`) y
   funciona con Claude, Gemini y OpenAI (Chat y Responses): los argumentos llegan ya como JSON validado.
   La IA puede llamarla en el mismo turno que escribe su texto. No necesita un viaje extra: el cliente aplica las
   órdenes y responde con un `tool_result` «ok» añadido al siguiente mensaje.
2. **Alternativa para modelos locales que no manejan herramientas:** un bloque al final del texto,
   `<raven-context>{...}</raven-context>`, que el cliente corta del texto antes de mostrarlo (también en
   *streaming*: el bloque no se pinta). Si el JSON no es válido, se ignora y se avisa a la IA en el siguiente turno.

### Seguridad de las órdenes

- La IA nunca toca las secciones `pinned`, la petición actual del usuario ni las últimas N secciones.
- Todas las órdenes se validan (ids existentes y activos); una orden inválida no aplica nada y se informa a la IA.
- Nada se borra de verdad: cada cambio queda en un registro con deshacer (por orden y por sesión).
- El usuario puede hacer lo mismo a mano (seleccionar secciones → «resumir», «quitar», «fijar») y pedirlo a la IA.
- Modo de aprobación opcional: mostrar «la IA propone sustituir #31–#36 por esto» antes de aplicar.

## Políticas de compactación (caché y coste)

Cambiar algo en medio del contexto invalida la caché del prefijo desde ese punto (caché de prompt de Claude, caché
implícita de OpenAI y Gemini, caché de KV de llama.cpp). Qué importa eso depende de **quién cobra**, así que la
política es **una opción por conector** (`context-policy`), no una regla única. La meta común es la misma: **menos
tokens en cada petición**, como una autocompactación continua.

| Política | Para | Cuándo se aplica una orden de la IA |
|---|---|---|
| `eager` | IA local (OpenAI-compatible en red local, sin precio por token) | **Al momento, siempre.** Sin umbrales ni controles extra: la IA decide cuándo compactar y el cliente lo hace. |
| `economic` | Servicios externos de pago | Según el coste (abajo). |

Por defecto, un conector local o con dirección privada (`localhost`, red local) es `eager` y el resto `economic`;
se puede cambiar por conector. Sin dato fiable, `economic`.

### `economic`: cuándo compensa

Una orden ahorra `T` tokens en cada petición futura, pero si toca una sección antigua obliga a reescribir en la
caché todo lo posterior (`P` tokens, más caros de escribir que de leer). Reglas:

1. **Digresión al final del contexto** (el caso típico: el prefijo anterior no cambia): se aplica **siempre y al
   momento**. No hay nada que reescribir, solo se ahorra.
2. **Cambio en una sección antigua:** se **aplica diferido**, cuando se cumpla lo primero de:
   la caché ha caducado por inactividad (el próximo envío la reescribiría igualmente), o el ahorro acumulado
   supera el coste de reescribir `P` en las peticiones que se esperan (`T` × turnos estimados > `P` × recargo).
   Mientras tanto la orden queda **pendiente** (se ve en la interfaz) y se agrupa con las siguientes en una sola.
3. Se informa a la IA del estado (`applied` / `pending`) para que no repita la orden.
4. Los conectores sin caché explícita se tratan igual (cambia el recargo, no la lógica). El recargo y la
   caducidad son valores por conector, ajustables, con los datos publicados como punto de partida.

Para la IA local no existe nada de esto: ni umbral de tokens, ni diferido, ni aprobación. (Un contexto muy largo
puede tardar en reprocesarse tras un cambio en medio; es tiempo, no dinero, y se acepta.)

### Común a ambas

- Conviene mantener estable el prompt de sistema y la lista de herramientas para no romper el prefijo.
- Se anima a la IA (en el prompt de sistema) a **compactar con frecuencia**: cerrar digresiones, resumir intentos
  fallidos, no esperar a que el contexto esté lleno.
- El modo de aprobación opcional (ver seguridad de las órdenes) es independiente de la política.

## Conexión con IA: reutilizar Como y Hazme

- **Conectores** (`Como.Core`: `IAiConnector`, Claude, Gemini, OpenAI-compatible, `SettingsStore`): se reutilizan tal cual
  (ya valen para IA local por el estándar OpenAI).
- **Clientes con herramientas** (`Hazme/Chat`: `IChatClient`, `ClaudeChat`, `GeminiChat`, `OpenAiChat`,
  `OpenAiResponsesChat`, `OpenAiAutoChat`): son `internal` y viven en el ejecutable `hazme`. Para usarlos desde Raven
  hay que **extraerlos a una biblioteca** (propuesta: `Como.Chat`, referenciada por `hazme` y Raven por
  `ProjectReference`). **Hecho (2026-12-08):** extraído a `Como/Como.Chat` (biblioteca pública, solo depende de `Como.Core`); `hazme` la referencia y compila en AOT. Raven la referencia por `ProjectReference`.
- Reutilizar también de Hazme: razonamiento visible (`ThinkingView`), reintentos y avisos del servicio (`Notice`),
  y el bucle de herramientas para dar a Raven herramientas propias más adelante.
- El historial de Raven **no** es el `List<ChatMessage>` de hazme: Raven mantiene su lista de secciones y genera el
  `ChatMessage[]` de cada petición a partir de las secciones activas.

## Orden de trabajo

1. Modelo de secciones y operaciones (`replace`, `rewrite`, `drop`, `pin`, deshacer) con pruebas xUnit, sin red.
2. Generación de la petición (ids visibles) y lectura de órdenes (herramienta y bloque).
3. Extraer `Como.Chat` y conectar un proveedor; probar con IA local (OpenAI-compatible).
4. Interfaz: secciones plegadas, restaurar, seleccionar y resumir a mano, aprobación.
5. Políticas `eager` (local) y `economic` (externo: inmediato al final del contexto, diferido en secciones antiguas).
