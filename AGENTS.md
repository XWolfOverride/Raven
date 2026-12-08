# Raven — AGENTS.md

Proyecto nuevo (2026-12-08): frontend de IA con avatar animado. Git lo gestiona el propietario: no hacer commit ni push sin que lo pida.

- C# / .NET 10 AOT + WolfGlue (`ProjectReference`). Chat en web; avatar en ventana acelerada Vulkan transparente.
- Decisiones: ver `DOC/DISENO.md` (avatar VRM, Vulkan por Raw3D, base común reutilizable, alfa por ventana en capas con lectura).
- Dependencia nueva en WolfGlue: `GlueSurfaceWindow` (`WolfGlue/DOC/VENTANAS-ACELERADAS.md`), sin implementar.
- Sin micrófono por ahora. Estado: solo diseño, sin código.

- Gestion del contexto por la IA (secciones con id, ordenes `replace`/`rewrite`/`drop`, herramienta `context`): `DOC/CONTEXTO.md`. Conectores y clientes: reutilizar los de Como/Hazme (usar `Como/Como.Chat` (ya extraída)).
