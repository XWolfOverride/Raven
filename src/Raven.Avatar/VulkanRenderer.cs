using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using static Raven.Avatar.Vk;

namespace Raven.Avatar;

/// <summary>
/// Dibujo del avatar con Vulkan en una imagen fuera de pantalla (MSAA 4× con resolución) que se lee a memoria de la CPU:
/// misma salida que <see cref="Rasterizer"/> (BGRA con alfa premultiplicado) para la ventana en capas.
/// La piel y las formas morfológicas se calculan en la CPU (<see cref="SceneGeometry"/>); la GPU rasteriza y sombrea.
/// </summary>
internal sealed unsafe class VulkanRenderer : IAvatarRenderer
{
    private const int Stride = 56;   // pos(12) + normal(12) + uv(8) + articulaciones 4×u16 (8) + pesos 4×f32 (16)

    private readonly AvatarModel _m;
    private readonly SceneGeometry _g;
    private readonly int _w, _h;
    private nint _instance, _pd, _dev, _queue, _cmd, _cmdUpload;
    private uint _family, _samples;
    private byte[] _memProps = new byte[600];
    private ulong _pool, _fence, _renderPass, _framebuffer, _setLayout, _pipeLayout, _sampler, _descPool;
    private ulong _imgResolve, _viewResolve, _imgMsaa, _viewMsaa, _imgDepth, _viewDepth;
    private ulong _bufRead, _bufVertex, _bufIndex;
    private byte* _readMap, _vertexMap;
    private readonly ulong[] _pipelines = new ulong[4];   // [blend*2 + doble cara]
    private readonly Dictionary<Texture, ulong> _texSets = [];
    private ulong _whiteSet, _bufJoints, _jointSetLayout, _jointSet;
    private byte* _jointMap;
    private readonly List<Draw> _draws = [];
    private int _jointSlots;
    private string _gpu = "";

    /// <summary>Una primitiva dibujable; <c>JointBase</c> es su primera matriz en el buffer de articulaciones.</summary>
    private sealed record Draw(Primitive Prim, int FirstVertex, int FirstIndex, ulong Set, Material? Mat, int Node, int Skin, int JointBase, int Mesh)
    {
        public float[]? MorphKey { get; set; }
    }

    public string Name => $"Vulkan ({_gpu})";

    public VulkanRenderer(AvatarModel model, int width, int height)
    {
        _m = model; _w = width; _h = height;
        _g = new SceneGeometry(model, width, height);
        try { Init(); }
        catch { Dispose(); throw; }
    }

    // ------------------------------------------------------------------ inicio

    private void Init()
    {
        fixed (byte* name = "Raven"u8)
        {
            var app = new ApplicationInfo { sType = AppInfo, pAppName = name, pEngineName = name, apiVersion = (1u << 22) | (1u << 12) };
            var ici = new InstanceCreateInfo { sType = InstanceInfo, pApp = &app };
            nint inst;
            Check(vkCreateInstance(&ici, null, &inst), "vkCreateInstance");
            _instance = inst;
        }

        uint n = 0;
        Check(vkEnumeratePhysicalDevices(_instance, &n, null), "vkEnumeratePhysicalDevices");
        if (n == 0) throw new InvalidOperationException("Vulkan: no hay GPU.");
        var devs = new nint[n];
        fixed (nint* pd = devs) Check(vkEnumeratePhysicalDevices(_instance, &n, pd), "vkEnumeratePhysicalDevices");

        // GPU discreta si la hay; si no, la primera con cola gráfica
        int best = -1, bestScore = -1;
        var props = new byte[1024];
        for (int i = 0; i < n; i++)
        {
            int fam = FindGraphicsFamily(devs[i]);
            if (fam < 0) continue;
            fixed (byte* pp = props) vkGetPhysicalDeviceProperties(devs[i], pp);
            uint type = BitConverter.ToUInt32(props, 16);   // 2 = discreta, 1 = integrada
            int score = type == 2 ? 3 : type == 1 ? 2 : 1;
            if (score > bestScore) { best = i; bestScore = score; _family = (uint)fam; _gpu = Encoding.UTF8.GetString(props, 20, 256).TrimEnd('\0'); }
        }
        if (best < 0) throw new InvalidOperationException("Vulkan: ninguna GPU con cola gráfica.");
        _pd = devs[best];

        fixed (byte* mp = _memProps) vkGetPhysicalDeviceMemoryProperties(_pd, mp);

        float prio = 1f;
        var qi = new DeviceQueueCreateInfo { sType = QueueInfo, family = _family, count = 1, pPriorities = &prio };
        var dci = new DeviceCreateInfo { sType = DeviceInfo, queueCount = 1, pQueues = &qi };
        nint dev;
        Check(vkCreateDevice(_pd, &dci, null, &dev), "vkCreateDevice");
        _dev = dev;
        nint q; vkGetDeviceQueue(_dev, _family, 0, &q); _queue = q;

        var cpi = new CommandPoolCreateInfo { sType = CmdPoolInfo, flags = 2, family = _family };
        ulong pool; Check(vkCreateCommandPool(_dev, &cpi, null, &pool), "vkCreateCommandPool"); _pool = pool;
        var cai = new CommandBufferAllocateInfo { sType = CmdAllocInfo, pool = _pool, level = 0, count = 1 };
        nint cb; Check(vkAllocateCommandBuffers(_dev, &cai, &cb), "vkAllocateCommandBuffers"); _cmd = cb;
        Check(vkAllocateCommandBuffers(_dev, &cai, &cb), "vkAllocateCommandBuffers"); _cmdUpload = cb;
        var fi = new FenceCreateInfo { sType = FenceInfo };
        ulong fence; Check(vkCreateFence(_dev, &fi, null, &fence), "vkCreateFence"); _fence = fence;

        _samples = PickSamples();
        CreateTargets();
        CreateRenderPassAndFramebuffer();
        CreatePipelines();
        CreateGeometry();
        CreateTextures();
    }

    private int FindGraphicsFamily(nint pd)
    {
        uint n = 0;
        vkGetPhysicalDeviceQueueFamilyProperties(pd, &n, null);
        var buf = new byte[n * 24];
        fixed (byte* p = buf) vkGetPhysicalDeviceQueueFamilyProperties(pd, &n, p);
        for (int i = 0; i < n; i++)
            if ((BitConverter.ToUInt32(buf, i * 24) & 1) != 0) return i;   // VK_QUEUE_GRAPHICS_BIT
        return -1;
    }

    private uint PickSamples()
    {
        uint Counts(uint format, uint usage)
        {
            ImageFormatProperties p;
            return vkGetPhysicalDeviceImageFormatProperties(_pd, format, 1, 0, usage, 0, &p) == 0 ? p.sampleCounts : 1;
        }
        uint ok = Counts(FormatB8G8R8A8, UsageColorAtt) & Counts(FormatD32, UsageDepthAtt);
        return (ok & 4) != 0 ? 4u : (ok & 2) != 0 ? 2u : 1u;
    }

    // ------------------------------------------------------------------ memoria, imágenes y buffers

    private uint FindMemoryType(uint bits, uint flags)
    {
        fixed (byte* p = _memProps)
        {
            uint count = *(uint*)p;
            for (uint i = 0; i < count; i++)
                if ((bits & (1u << (int)i)) != 0 && (*(uint*)(p + 4 + i * 8) & flags) == flags) return i;
        }
        throw new InvalidOperationException("Vulkan: sin tipo de memoria adecuado.");
    }

    private ulong Allocate(MemoryRequirements req, uint flags)
    {
        var ai = new MemoryAllocateInfo { sType = MemAlloc, size = req.size, typeIndex = FindMemoryType(req.typeBits, flags) };
        ulong mem; Check(vkAllocateMemory(_dev, &ai, null, &mem), "vkAllocateMemory");
        return mem;
    }

    private ulong CreateImage(int w, int h, uint mips, uint format, uint samples, uint usage)
    {
        var ci = new ImageCreateInfo
        {
            sType = ImageInfo, imageType = 1, format = format, w = (uint)w, h = (uint)h, d = 1, mips = mips, layers = 1,
            samples = samples, tiling = 0, usage = usage, initialLayout = LayoutUndefined,
        };
        ulong img; Check(vkCreateImage(_dev, &ci, null, &img), "vkCreateImage");
        MemoryRequirements req; vkGetImageMemoryRequirements(_dev, img, &req);
        Check(vkBindImageMemory(_dev, img, Allocate(req, MemDeviceLocal), 0), "vkBindImageMemory");
        return img;
    }

    private ulong CreateView(ulong image, uint format, uint aspect, uint mips = 1)
    {
        var vi = new ImageViewCreateInfo { sType = ImageViewInfo, image = image, viewType = 1, format = format, aspect = aspect, mipCount = mips, layerCount = 1 };
        ulong v; Check(vkCreateImageView(_dev, &vi, null, &v), "vkCreateImageView");
        return v;
    }

    private ulong CreateBuffer(ulong size, uint usage, out byte* map)
    {
        var bi = new BufferCreateInfo { sType = BufferInfo, size = size, usage = usage };
        ulong buf; Check(vkCreateBuffer(_dev, &bi, null, &buf), "vkCreateBuffer");
        MemoryRequirements req; vkGetBufferMemoryRequirements(_dev, buf, &req);
        ulong mem = Allocate(req, MemHostVisible | MemHostCoherent);
        Check(vkBindBufferMemory(_dev, buf, mem, 0), "vkBindBufferMemory");
        void* p; Check(vkMapMemory(_dev, mem, 0, size, 0, &p), "vkMapMemory");
        map = (byte*)p;
        return buf;
    }

    private void CreateTargets()
    {
        _imgResolve = CreateImage(_w, _h, 1, FormatB8G8R8A8, 1, UsageColorAtt | UsageTransferSrc);
        _viewResolve = CreateView(_imgResolve, FormatB8G8R8A8, 1);
        if (_samples > 1)
        {
            _imgMsaa = CreateImage(_w, _h, 1, FormatB8G8R8A8, _samples, UsageColorAtt);
            _viewMsaa = CreateView(_imgMsaa, FormatB8G8R8A8, 1);
        }
        _imgDepth = CreateImage(_w, _h, 1, FormatD32, _samples, UsageDepthAtt);
        _viewDepth = CreateView(_imgDepth, FormatD32, 2);
        _bufRead = CreateBuffer((ulong)(_w * _h * 4), UsageTransferDst, out _readMap);
    }

    // ------------------------------------------------------------------ render pass y pipelines

    private void CreateRenderPassAndFramebuffer()
    {
        bool msaa = _samples > 1;
        // adjuntos: [color MSAA], depth, [resolve]   (sin MSAA: color directo en la imagen final)
        var atts = stackalloc AttachmentDescription[3];
        int na = 0, iColor, iDepth, iResolve = -1;
        if (msaa)
        {
            iColor = na; atts[na++] = new AttachmentDescription { format = FormatB8G8R8A8, samples = _samples, loadOp = 1, storeOp = 1, stLoadOp = 2, stStoreOp = 1, initialLayout = LayoutUndefined, finalLayout = LayoutColorAtt };
            iDepth = na; atts[na++] = new AttachmentDescription { format = FormatD32, samples = _samples, loadOp = 1, storeOp = 1, stLoadOp = 2, stStoreOp = 1, initialLayout = LayoutUndefined, finalLayout = LayoutDepthAtt };
            iResolve = na; atts[na++] = new AttachmentDescription { format = FormatB8G8R8A8, samples = 1, loadOp = 2, storeOp = 0, stLoadOp = 2, stStoreOp = 1, initialLayout = LayoutUndefined, finalLayout = LayoutTransferSrc };
        }
        else
        {
            iColor = na; atts[na++] = new AttachmentDescription { format = FormatB8G8R8A8, samples = 1, loadOp = 1, storeOp = 0, stLoadOp = 2, stStoreOp = 1, initialLayout = LayoutUndefined, finalLayout = LayoutTransferSrc };
            iDepth = na; atts[na++] = new AttachmentDescription { format = FormatD32, samples = 1, loadOp = 1, storeOp = 1, stLoadOp = 2, stStoreOp = 1, initialLayout = LayoutUndefined, finalLayout = LayoutDepthAtt };
        }
        var colorRef = new AttachmentReference { attachment = (uint)iColor, layout = LayoutColorAtt };
        var depthRef = new AttachmentReference { attachment = (uint)iDepth, layout = LayoutDepthAtt };
        var resolveRef = new AttachmentReference { attachment = (uint)Math.Max(iResolve, 0), layout = LayoutColorAtt };
        var sub = new SubpassDescription { colorCount = 1, pColors = &colorRef, pDepth = &depthRef, pResolves = msaa ? &resolveRef : null };
        var deps = stackalloc SubpassDependency[2];
        deps[0] = new SubpassDependency { src = ExternalSubpass, dst = 0, srcStage = StageColorOut | StageEarlyFrag, dstStage = StageColorOut | StageEarlyFrag, dstAccess = AccColorWrite | AccDepthWrite };
        deps[1] = new SubpassDependency { src = 0, dst = ExternalSubpass, srcStage = StageColorOut, dstStage = StageTransfer, srcAccess = AccColorWrite, dstAccess = AccTransferRead };
        var rpi = new RenderPassCreateInfo { sType = RenderPassInfo, attCount = (uint)na, pAtts = atts, subpassCount = 1, pSubpasses = &sub, depCount = 2, pDeps = deps };
        ulong rp; Check(vkCreateRenderPass(_dev, &rpi, null, &rp), "vkCreateRenderPass"); _renderPass = rp;

        var views = stackalloc ulong[3];
        if (msaa) { views[0] = _viewMsaa; views[1] = _viewDepth; views[2] = _viewResolve; }
        else { views[0] = _viewResolve; views[1] = _viewDepth; }
        var fci = new FramebufferCreateInfo { sType = FramebufferInfo, renderPass = _renderPass, attCount = (uint)na, pAtts = views, w = (uint)_w, h = (uint)_h, layers = 1 };
        ulong fb; Check(vkCreateFramebuffer(_dev, &fci, null, &fb), "vkCreateFramebuffer"); _framebuffer = fb;
    }

    private ulong LoadShader(string name)
    {
        using var s = typeof(VulkanRenderer).Assembly.GetManifestResourceStream("shaders/" + name)
            ?? throw new InvalidOperationException("Falta el shader " + name);
        var bytes = new byte[s.Length];
        s.ReadExactly(bytes);
        fixed (byte* p = bytes)
        {
            var ci = new ShaderModuleCreateInfo { sType = ShaderInfo, codeSize = (nuint)bytes.Length, pCode = (uint*)p };
            ulong mod; Check(vkCreateShaderModule(_dev, &ci, null, &mod), "vkCreateShaderModule");
            return mod;
        }
    }

    private void CreatePipelines()
    {
        var binding = new DescriptorSetLayoutBinding { binding = 0, type = 1, count = 1, stages = 0x10 };
        var sli = new DescriptorSetLayoutCreateInfo { sType = SetLayoutInfo, count = 1, pBindings = &binding };
        ulong sl; Check(vkCreateDescriptorSetLayout(_dev, &sli, null, &sl), "vkCreateDescriptorSetLayout"); _setLayout = sl;
        var pcr = new PushConstantRange { stages = 0x11, offset = 0, size = 96 };
        var jb = new DescriptorSetLayoutBinding { binding = 0, type = DescStorageBuffer, count = 1, stages = 1 };
        var jli = new DescriptorSetLayoutCreateInfo { sType = SetLayoutInfo, count = 1, pBindings = &jb };
        ulong jl; Check(vkCreateDescriptorSetLayout(_dev, &jli, null, &jl), "vkCreateDescriptorSetLayout"); _jointSetLayout = jl;
        var layouts = stackalloc ulong[2] { _setLayout, _jointSetLayout };
        var pli = new PipelineLayoutCreateInfo { sType = PipelineLayoutInfo, setCount = 2, pSets = layouts, pcCount = 1, pPcs = &pcr };
        ulong pl; Check(vkCreatePipelineLayout(_dev, &pli, null, &pl), "vkCreatePipelineLayout"); _pipeLayout = pl;

        ulong vs = LoadShader("avatar.vert.spv"), fs = LoadShader("avatar.frag.spv");
        byte* main = stackalloc byte[5] { (byte)'m', (byte)'a', (byte)'i', (byte)'n', 0 };
        var stages = stackalloc PipelineShaderStageCreateInfo[2];
        stages[0] = new PipelineShaderStageCreateInfo { sType = StageInfo, stage = 1, module = vs, pName = main };
        stages[1] = new PipelineShaderStageCreateInfo { sType = StageInfo, stage = 0x10, module = fs, pName = main };

        var vb = new VertexBinding { binding = 0, stride = Stride, rate = 0 };
        var va = stackalloc VertexAttribute[5];
        va[0] = new VertexAttribute { location = 0, format = FormatRgb32F, offset = 0 };
        va[1] = new VertexAttribute { location = 1, format = FormatRgb32F, offset = 12 };
        va[2] = new VertexAttribute { location = 2, format = FormatRg32F, offset = 24 };
        va[3] = new VertexAttribute { location = 3, format = FormatRgba16Uint, offset = 32 };
        va[4] = new VertexAttribute { location = 4, format = FormatRgba32F, offset = 40 };
        var vin = new PipelineVertexInputStateCreateInfo { sType = VertexInputInfo, bindCount = 1, pBindings = &vb, attrCount = 5, pAttrs = va };
        var ia = new PipelineInputAssemblyStateCreateInfo { sType = InputAsmInfo, topology = 3 };
        var vps = new PipelineViewportStateCreateInfo { sType = ViewportInfo, vpCount = 1, scCount = 1 };
        var ms = new PipelineMultisampleStateCreateInfo { sType = MultisampleInfo, samples = _samples };
        var dyn = stackalloc uint[2] { 0, 1 };
        var dsi = new PipelineDynamicStateCreateInfo { sType = DynamicInfo, count = 2, pStates = dyn };

        for (int i = 0; i < 4; i++)
        {
            bool blend = i >= 2, doubleSided = (i & 1) != 0;
            var raster = new PipelineRasterizationStateCreateInfo { sType = RasterInfo, polygon = 0, cull = doubleSided ? 0u : 2u, frontFace = 0, lineWidth = 1f };
            var depth = new PipelineDepthStencilStateCreateInfo { sType = DepthInfo, depthTest = 1, depthWrite = blend ? 0u : 1u, depthCompare = 1 };
            var att = new BlendAttachmentState { enable = blend ? 1u : 0u, srcColor = 1, dstColor = 7, colorOp = 0, srcAlpha = 1, dstAlpha = 7, alphaOp = 0, writeMask = 0xF };
            var cb = new PipelineColorBlendStateCreateInfo { sType = BlendInfo, attCount = 1, pAtts = &att };
            var gpi = new GraphicsPipelineCreateInfo
            {
                sType = PipelineInfo, stageCount = 2, pStages = stages, pVertexInput = &vin, pInputAsm = &ia, pViewport = &vps,
                pRaster = &raster, pMulti = &ms, pDepth = &depth, pBlend = &cb, pDynamic = &dsi,
                layout = _pipeLayout, renderPass = _renderPass, subpass = 0, baseIndex = -1,
            };
            ulong pipe; Check(vkCreateGraphicsPipelines(_dev, 0, 1, &gpi, null, &pipe), "vkCreateGraphicsPipelines");
            _pipelines[i] = pipe;
        }
    }

    // ------------------------------------------------------------------ geometría y texturas

    private void CreateGeometry()
    {
        // Una entrada por primitiva dibujable, en orden de nodos. Cada nodo con malla reserva sus matrices de articulación
        // (las de su piel, o una sola —la del nodo— si no tiene piel).
        var plan = new List<(int Node, int Mesh, int Skin, Primitive Prim)>();
        for (int ni = 0; ni < _m.Nodes.Count; ni++)
        {
            var node = _m.Nodes[ni];
            if (node.Mesh < 0 || node.Mesh >= _m.Meshes.Count) continue;
            int skin = node.Skin >= 0 && node.Skin < _m.Skins.Count ? node.Skin : -1;
            foreach (var p in _m.Meshes[node.Mesh].Primitives) plan.Add((ni, node.Mesh, skin, p));
        }
        int verts = plan.Sum(x => x.Prim.Positions.Length), indices = plan.Sum(x => x.Prim.Indices.Length);
        _bufVertex = CreateBuffer((ulong)Math.Max(verts, 1) * Stride, BufVertex, out _vertexMap);
        _bufIndex = CreateBuffer((ulong)Math.Max(indices, 1) * 4, BufIndex, out var indexMap);

        var white = new Texture { Width = 1, Height = 1, Rgba = [255, 255, 255, 255] };
        var textures = _m.Materials.Select(m => m.Texture).Where(t => t != null).Distinct().Cast<Texture>().ToList();
        var sizes = stackalloc DescriptorPoolSize[2];
        sizes[0] = new DescriptorPoolSize { type = 1, count = (uint)textures.Count + 1 };
        sizes[1] = new DescriptorPoolSize { type = DescStorageBuffer, count = 1 };
        var dpi = new DescriptorPoolCreateInfo { sType = PoolInfo, maxSets = (uint)textures.Count + 2, sizeCount = 2, pSizes = sizes };
        ulong dp; Check(vkCreateDescriptorPool(_dev, &dpi, null, &dp), "vkCreateDescriptorPool"); _descPool = dp;

        var sci = new SamplerCreateInfo { sType = SamplerInfo, mag = 1, min = 1, mipMode = 1, addrU = 0, addrV = 0, addrW = 0, minLod = 0, maxLod = 16f };
        ulong smp; Check(vkCreateSampler(_dev, &sci, null, &smp), "vkCreateSampler"); _sampler = smp;

        _whiteSet = MakeTextureSet(white);
        foreach (var t in textures) _texSets[t] = MakeTextureSet(t);

        // los nodos con la misma malla comparten matrices solo si comparten nodo: una reserva por nodo
        var jointBase = new Dictionary<int, int>();
        int slots = 0;
        foreach (var (node, _, skin, _) in plan)
            if (jointBase.TryAdd(node, slots)) slots += skin >= 0 ? _m.Skins[skin].Joints.Length : 1;
        _jointSlots = slots;

        int vOff = 0, iOff = 0;
        var idx = (uint*)indexMap;
        foreach (var (node, mesh, skin, p) in plan)
        {
            Material? mat = p.Material >= 0 && p.Material < _m.Materials.Count ? _m.Materials[p.Material] : null;
            ulong set = mat?.Texture is { } tx && _texSets.TryGetValue(tx, out var s) ? s : _whiteSet;
            _draws.Add(new Draw(p, vOff, iOff, set, mat, node, skin, jointBase[node], mesh));
            for (int i = 0; i < p.Indices.Length; i++) idx[iOff + i] = (uint)p.Indices[i];

            // datos de vértice que no cambian: normal, uv, articulaciones y pesos (la posición se escribe aparte)
            bool skinned = skin >= 0 && p.Joints.Length >= p.Positions.Length * 4;
            var v = _vertexMap + (long)vOff * Stride;
            for (int i = 0; i < p.Positions.Length; i++, v += Stride)
            {
                var f = (float*)v;
                f[0] = p.Positions[i].X; f[1] = p.Positions[i].Y; f[2] = p.Positions[i].Z;
                f[3] = p.Normals[i].X; f[4] = p.Normals[i].Y; f[5] = p.Normals[i].Z;
                bool uv = p.Uvs.Length == p.Positions.Length;
                f[6] = uv ? p.Uvs[i].X : 0; f[7] = uv ? p.Uvs[i].Y : 0;
                var j = (ushort*)(v + 32);
                var w = (float*)(v + 40);
                for (int k = 0; k < 4; k++)
                {
                    j[k] = skinned ? p.Joints[i * 4 + k] : (ushort)0;
                    w[k] = skinned ? p.Weights[i * 4 + k] : k == 0 ? 1f : 0f;
                }
            }
            vOff += p.Positions.Length; iOff += p.Indices.Length;
        }

        // buffer de matrices de articulación (storage, visible para la CPU) y su descriptor set
        _bufJoints = CreateBuffer((ulong)Math.Max(slots, 1) * 64, BufStorage, out _jointMap);
        ulong jl = _jointSetLayout, js;
        var ai = new DescriptorSetAllocateInfo { sType = SetAllocInfo, pool = _descPool, count = 1, pLayouts = &jl };
        Check(vkAllocateDescriptorSets(_dev, &ai, &js), "vkAllocateDescriptorSets"); _jointSet = js;
        var bi = new DescriptorBufferInfo { buffer = _bufJoints, offset = 0, range = (ulong)Math.Max(slots, 1) * 64 };
        var w2 = new WriteDescriptorSet { sType = WriteSet, set = _jointSet, binding = 0, count = 1, type = DescStorageBuffer, pBuffer = &bi };
        vkUpdateDescriptorSets(_dev, 1, &w2, 0, null);
    }

    /// <summary>Matrices de articulación de este fotograma (IBM × mundo) y formas morfológicas que hayan cambiado.</summary>
    private void UpdatePose()
    {
        var m = (Matrix4x4*)_jointMap;
        int doneNode = -1;
        foreach (var d in _draws)
        {
            if (d.Node == doneNode) continue;   // las primitivas de un mismo nodo van seguidas
            doneNode = d.Node;
            if (d.Skin >= 0)
            {
                var sk = _m.Skins[d.Skin];
                for (int j = 0; j < sk.Joints.Length; j++) m[d.JointBase + j] = sk.InverseBind[j] * _m.Nodes[sk.Joints[j]].World;
            }
            else m[d.JointBase] = _m.Nodes[d.Node].World;
        }

        foreach (var d in _draws)
        {
            var p = d.Prim;
            if (p.Morphs.Length == 0) continue;
            var w = _m.Meshes[d.Mesh].MorphWeights;
            if (d.MorphKey != null && d.MorphKey.AsSpan().SequenceEqual(w)) continue;
            if (d.MorphKey == null && !w.Any(x => x > 0)) { d.MorphKey = (float[])w.Clone(); continue; }
            d.MorphKey = (float[])w.Clone();
            var v = _vertexMap + (long)d.FirstVertex * Stride;
            for (int i = 0; i < p.Positions.Length; i++, v += Stride)
            {
                var pos = p.Positions[i];
                for (int k = 0; k < p.Morphs.Length && k < w.Length; k++)
                    if (w[k] > 0) pos += p.Morphs[k][i] * w[k];
                var f = (float*)v;
                f[0] = pos.X; f[1] = pos.Y; f[2] = pos.Z;
            }
        }
    }

    private void CreateTextures() { /* las texturas se suben en CreateGeometry (MakeTextureSet) */ }

    private ulong MakeTextureSet(Texture t)
    {
        uint mips = (uint)(Math.Floor(Math.Log2(Math.Max(t.Width, t.Height))) + 1);
        ulong img = CreateImage(t.Width, t.Height, mips, FormatR8G8B8A8, 1, UsageSampled | UsageTransferDst | UsageTransferSrc);
        ulong view = CreateView(img, FormatR8G8B8A8, 1, mips);
        ulong stage = CreateBuffer((ulong)t.Rgba.Length, UsageTransferSrc, out var map);
        fixed (byte* src = t.Rgba) Buffer.MemoryCopy(src, map, t.Rgba.Length, t.Rgba.Length);

        OneShot(cb =>
        {
            Barrier(cb, img, 0, mips, LayoutUndefined, LayoutTransferDst, 0, AccTransferWrite, StageTop, StageTransfer);
            var copy = new BufferImageCopy { sub = new SubresourceLayers { aspect = 1, mip = 0, layerCount = 1 }, w = (uint)t.Width, h = (uint)t.Height, d = 1 };
            vkCmdCopyBufferToImage(cb, stage, img, LayoutTransferDst, 1, &copy);
            int mw = t.Width, mh = t.Height;
            for (uint i = 1; i < mips; i++)
            {
                Barrier(cb, img, i - 1, 1, LayoutTransferDst, LayoutTransferSrc, AccTransferWrite, AccTransferRead, StageTransfer, StageTransfer);
                int nw = Math.Max(1, mw / 2), nh = Math.Max(1, mh / 2);
                var blit = new ImageBlit
                {
                    src = new SubresourceLayers { aspect = 1, mip = i - 1, layerCount = 1 }, sx1 = mw, sy1 = mh, sz1 = 1,
                    dst = new SubresourceLayers { aspect = 1, mip = i, layerCount = 1 }, dx1 = nw, dy1 = nh, dz1 = 1,
                };
                vkCmdBlitImage(cb, img, LayoutTransferSrc, img, LayoutTransferDst, 1, &blit, 1);
                Barrier(cb, img, i - 1, 1, LayoutTransferSrc, LayoutShaderRead, AccTransferRead, AccShaderRead, StageTransfer, StageFragment);
                mw = nw; mh = nh;
            }
            Barrier(cb, img, mips - 1, 1, LayoutTransferDst, LayoutShaderRead, AccTransferWrite, AccShaderRead, StageTransfer, StageFragment);
        });

        ulong layout = _setLayout, set;
        var ai = new DescriptorSetAllocateInfo { sType = SetAllocInfo, pool = _descPool, count = 1, pLayouts = &layout };
        Check(vkAllocateDescriptorSets(_dev, &ai, &set), "vkAllocateDescriptorSets");
        var di = new DescriptorImageInfo { sampler = _sampler, view = view, layout = LayoutShaderRead };
        var w = new WriteDescriptorSet { sType = WriteSet, set = set, binding = 0, count = 1, type = 1, pImage = &di };
        vkUpdateDescriptorSets(_dev, 1, &w, 0, null);
        return set;
    }

    private void Barrier(nint cb, ulong img, uint baseMip, uint mipCount, uint oldL, uint newL, uint srcAcc, uint dstAcc, uint srcStage, uint dstStage)
    {
        var b = new ImageMemoryBarrier
        {
            sType = ImageBarrier, srcAccess = srcAcc, dstAccess = dstAcc, oldLayout = oldL, newLayout = newL,
            srcQf = QueueIgnored, dstQf = QueueIgnored, image = img, aspect = 1, baseMip = baseMip, mipCount = mipCount, layerCount = 1,
        };
        vkCmdPipelineBarrier(cb, srcStage, dstStage, 0, 0, null, 0, null, 1, &b);
    }

    private void OneShot(Action<nint> record)
    {
        Check(vkResetCommandBuffer(_cmdUpload, 0), "vkResetCommandBuffer");
        var bi = new CommandBufferBeginInfo { sType = CmdBeginInfo, flags = 1 };
        Check(vkBeginCommandBuffer(_cmdUpload, &bi), "vkBeginCommandBuffer");
        record(_cmdUpload);
        Check(vkEndCommandBuffer(_cmdUpload), "vkEndCommandBuffer");
        nint cb = _cmdUpload;
        var si = new SubmitInfo { sType = SubmitType, cmdCount = 1, pCmds = &cb };
        Check(vkQueueSubmit(_queue, 1, &si, 0), "vkQueueSubmit");
        Check(vkQueueWaitIdle(_queue), "vkQueueWaitIdle");
    }

    // ------------------------------------------------------------------ fotograma

    [StructLayout(LayoutKind.Sequential)]
    private struct PushConstants { public Matrix4x4 Vp; public Vector4 Color; public Vector4 Params; }

    public void Render(byte* dst)
    {
        UpdatePose();   // matrices de articulación y formas morfológicas; la piel la aplica la GPU

        Check(vkResetCommandBuffer(_cmd, 0), "vkResetCommandBuffer");
        var bi = new CommandBufferBeginInfo { sType = CmdBeginInfo, flags = 1 };
        Check(vkBeginCommandBuffer(_cmd, &bi), "vkBeginCommandBuffer");

        var clears = stackalloc ClearValue[3];
        clears[0] = default;                                   // color transparente
        clears[1] = new ClearValue { a = 1f };                 // profundidad 1
        clears[2] = default;
        var rpb = new RenderPassBeginInfo
        {
            sType = RenderPassBegin, renderPass = _renderPass, framebuffer = _framebuffer, w = (uint)_w, h = (uint)_h,
            clearCount = 3, pClears = clears,
        };
        vkCmdBeginRenderPass(_cmd, &rpb, 0);
        var vp = new Viewport { x = 0, y = _h, w = _w, h = -_h, minD = 0, maxD = 1 };   // altura negativa: Y hacia arriba como en GL
        var sc = new Rect2D { w = (uint)_w, h = (uint)_h };
        vkCmdSetViewport(_cmd, 0, 1, &vp);
        vkCmdSetScissor(_cmd, 0, 1, &sc);
        ulong vb = _bufVertex, off = 0;
        vkCmdBindVertexBuffers(_cmd, 0, 1, &vb, &off);
        vkCmdBindIndexBuffer(_cmd, _bufIndex, 0, 1);
        ulong jointSet = _jointSet;
        vkCmdBindDescriptorSets(_cmd, 0, _pipeLayout, 1, 1, &jointSet, 0, null);

        var viewProj = _g.ViewProj;
        int lastPipe = -1; ulong lastSet = 0;
        foreach (var pass in new[] { AlphaMode.Opaque, AlphaMode.Mask, AlphaMode.Blend })
            foreach (var dr in _draws)
            {
                var mat = dr.Mat;
                if ((mat?.Alpha ?? AlphaMode.Opaque) != pass) continue;
                int pipe = (pass == AlphaMode.Blend ? 2 : 0) + ((mat?.DoubleSided ?? false) ? 1 : 0);
                if (pipe != lastPipe) { vkCmdBindPipeline(_cmd, 0, _pipelines[pipe]); lastPipe = pipe; }
                if (dr.Set != lastSet) { ulong set = dr.Set; vkCmdBindDescriptorSets(_cmd, 0, _pipeLayout, 0, 1, &set, 0, null); lastSet = dr.Set; }
                var pc = new PushConstants
                {
                    Vp = viewProj,
                    Color = mat?.BaseColor ?? new Vector4(0.8f, 0.8f, 0.8f, 1f),
                    Params = new Vector4(mat?.Cutoff ?? 0.5f, pass == AlphaMode.Blend ? 2f : pass == AlphaMode.Mask ? 1f : 0f, dr.JointBase, 0),
                };
                vkCmdPushConstants(_cmd, _pipeLayout, 0x11, 0, 96, &pc);
                vkCmdDrawIndexed(_cmd, (uint)dr.Prim.Indices.Length, 1, (uint)dr.FirstIndex, dr.FirstVertex, 0);
            }
        vkCmdEndRenderPass(_cmd);

        // la imagen resuelta ya queda en TRANSFER_SRC (layout final del render pass): copiar a la memoria visible
        var region = new BufferImageCopy { sub = new SubresourceLayers { aspect = 1, layerCount = 1 }, w = (uint)_w, h = (uint)_h, d = 1 };
        vkCmdCopyImageToBuffer(_cmd, _imgResolve, LayoutTransferSrc, _bufRead, 1, &region);
        var bb = new BufferMemoryBarrier { sType = BufferBarrier, srcAccess = AccTransferWrite, dstAccess = AccHostRead, srcQf = QueueIgnored, dstQf = QueueIgnored, buffer = _bufRead, size = ulong.MaxValue };
        vkCmdPipelineBarrier(_cmd, StageTransfer, StageHost, 0, 0, null, 1, &bb, 0, null);
        Check(vkEndCommandBuffer(_cmd), "vkEndCommandBuffer");

        nint cb = _cmd; ulong fence = _fence;
        var si = new SubmitInfo { sType = SubmitType, cmdCount = 1, pCmds = &cb };
        Check(vkQueueSubmit(_queue, 1, &si, fence), "vkQueueSubmit");
        Check(vkWaitForFences(_dev, 1, &fence, 1, ulong.MaxValue), "vkWaitForFences");
        Check(vkResetFences(_dev, 1, &fence), "vkResetFences");
        Buffer.MemoryCopy(_readMap, dst, _w * _h * 4, _w * _h * 4);
    }

    public void Dispose()
    {
        if (_dev != 0) { vkDeviceWaitIdle(_dev); vkDestroyDevice(_dev, null); _dev = 0; }
        if (_instance != 0) { vkDestroyInstance(_instance, null); _instance = 0; }
    }
}
