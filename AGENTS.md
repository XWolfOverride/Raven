# Raven — AGENTS.md

Proyecto nuevo (2026-12-08): frontend de IA con avatar animado. Git: los commits y el push los gestiona la IA, agrupados con sentido (no uno por cambio).

- C# / .NET 10 AOT + WolfGlue (`ProjectReference`). Chat en web; avatar en ventana acelerada Vulkan transparente.
- Decisiones: ver `DOC/DISENO.md` (avatar VRM, Vulkan por Raw3D, base común reutilizable, alfa por ventana en capas con lectura).
- Dependencia nueva en WolfGlue: `GlueSurfaceWindow` (`WolfGlue/DOC/VENTANAS-ACELERADAS.md`), sin implementar.
- Sin micrófono por ahora. Estado: modelo de contexto hecho (`src/Raven.Core/Context`: secciones, órdenes, deshacer, lector JSON; 36 pruebas en `tests/Raven.Tests`). `src/Raven.Ai`: prompt y herramienta `context`, petición con ids, bloque `<raven-context>` y `ChatSession` sobre `IChatClient` de `Como.Chat` (referencia por ruta de hermano `../Como`, pasará a submódulo); 127 pruebas (con IA de mentira) (incluye la pasada de compactación aparte, `ContextCompactor`, para modelos pequeños: DOC/CONTEXTO.md), sin red real. Interfaz de chat en `src/Raven` (WolfGlue: ajustes, tarjetas de resumen con «Ver original»/«Restaurar», deshacer, medidor de tokens; 72 pruebas); probada con Qwen 9B real. Avatar de escritorio (`src/Raven.Avatar`, `DOC/AVATAR.md`): lector VRM/GLB, animación y dibujo por CPU en ventana transparente de Windows; probado con VRM reales; los avatares propios van en `Models/` (no se publica). Dibujo con Vulkan propio (`Vk.cs`, piel en GPU, shaders SPIR-V incrustados; respaldo CPU). Comportamiento (personalidad, ánimo, pensamientos en reposo, emociones, mirada, bocadillo): `DOC/COMPORTAMIENTO.md` (M1 y guiones con botones de opciones hechos; M2 animaciones de la IA y M3 escritorio, pendientes). Falta: política `economic`, Raw3D, persistencia. Compilar y probar: `dotnet test Raven.slnx`. Sonda contra una IA real: `dotnet run --project tools/RavenProbe -- <base-url/v1> <modelo> [inline|pass|both]`.

- Gestion del contexto por la IA (secciones con id, ordenes `replace`/`rewrite`/`drop`, herramienta `context`): `DOC/CONTEXTO.md`. Conectores y clientes: reutilizar los de Como/Hazme (usar `Como/Como.Chat` (ya extraída)).

- Conversor FBX a VRM propio (sin Blender): `tools/Fbx2Vrm`, `DOC/FBX-A-VRM.md`; visor a PNG de un VRM: `tools/AvatarShot`. El lector decodifica JPEG base (`JpegDecoder`) y expresiones `custom` de VRM 1.0.
