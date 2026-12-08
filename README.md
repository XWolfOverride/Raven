# Raven

Frontend de IA de escritorio, en concepto parecido a los chats de código de ChatGPT o Claude, con un añadido: un
**avatar animado** (formato VRM, el que usan los VTubers y que se descarga de Internet) que vive como ventana
transparente sobre el escritorio, se arrastra y responde a clics.

- Interfaz del chat: HTML/CSS/JS sobre [WolfGlue](../WolfGlue) (C# .NET 10 AOT).
- Avatar: ventana acelerada de WolfGlue (`GlueSurfaceWindow`) con Vulkan (base común Raw3D) y alfa sobre el escritorio.
- Micrófono: previsto (el avatar tendrá sus opciones), **sin implementar por ahora**.

Estado: diseño. Ver [DOC/DISENO.md](DOC/DISENO.md).
