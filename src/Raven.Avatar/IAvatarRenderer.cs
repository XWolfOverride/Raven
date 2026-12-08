namespace Raven.Avatar;

/// <summary>Dibuja el estado actual del avatar en una imagen BGRA con alfa premultiplicado.</summary>
public unsafe interface IAvatarRenderer : IDisposable
{
    /// <summary>«CPU» o «Vulkan (nombre de la GPU)».</summary>
    string Name { get; }

    /// <summary>Escribe <c>ancho*alto*4</c> bytes en <paramref name="dst"/>.</summary>
    void Render(byte* dst);
}

public static class AvatarRenderers
{
    /// <summary>
    /// Vulkan si hay GPU y el sistema lo permite; si no, CPU. <c>RAVEN_RENDER=cpu|vulkan</c> fuerza uno.
    /// </summary>
    public static IAvatarRenderer Create(AvatarModel model, int width, int height, out string? note)
    {
        note = null;
        var want = Environment.GetEnvironmentVariable("RAVEN_RENDER")?.ToLowerInvariant();
        if (want != "cpu")
        {
            try { return new VulkanRenderer(model, width, height); }
            catch (Exception e)
            {
                note = "Vulkan no disponible (" + e.Message + "); se dibuja por CPU.";
                if (want == "vulkan") throw;
            }
        }
        return new Rasterizer(model, width, height, width * height > 600_000 ? 1 : 2);
    }
}
