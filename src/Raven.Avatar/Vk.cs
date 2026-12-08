using System.Runtime.InteropServices;

namespace Raven.Avatar;

/// <summary>Lo mínimo de Vulkan 1.1 que usa el avatar: llamadas directas a vulkan-1.dll, sin bibliotecas.</summary>
internal static unsafe class Vk
{
    private const string Lib = "vulkan-1.dll";

    // ---- tipos de estructura (sType) ----
    public const uint AppInfo = 0, InstanceInfo = 1, QueueInfo = 2, DeviceInfo = 3, SubmitType = 4, MemAlloc = 5, FenceInfo = 8,
        BufferInfo = 12, ImageInfo = 14, ImageViewInfo = 15, ShaderInfo = 16, StageInfo = 18, VertexInputInfo = 19, InputAsmInfo = 20,
        ViewportInfo = 22, RasterInfo = 23, MultisampleInfo = 24, DepthInfo = 25, BlendInfo = 26, DynamicInfo = 27, PipelineInfo = 28,
        PipelineLayoutInfo = 30, SamplerInfo = 31, SetLayoutInfo = 32, PoolInfo = 33, SetAllocInfo = 34, WriteSet = 35,
        FramebufferInfo = 37, RenderPassInfo = 38, CmdPoolInfo = 39, CmdAllocInfo = 40, CmdBeginInfo = 42, RenderPassBegin = 43,
        BufferBarrier = 44, ImageBarrier = 45;

    // ---- constantes ----
    public const uint FormatRgba16Uint = 95, FormatRgba32F = 109, DescStorageBuffer = 7;
    public const uint FormatR8G8B8A8 = 37, FormatB8G8R8A8 = 44, FormatD32 = 126, FormatRgb32F = 106, FormatRg32F = 103;
    public const uint LayoutUndefined = 0, LayoutColorAtt = 2, LayoutDepthAtt = 3, LayoutShaderRead = 5, LayoutTransferSrc = 6, LayoutTransferDst = 7;
    public const uint UsageTransferSrc = 1, UsageTransferDst = 2, UsageSampled = 4, UsageColorAtt = 0x10, UsageDepthAtt = 0x20;
    public const uint BufIndex = 0x40, BufVertex = 0x80, BufStorage = 0x20;
    public const uint MemDeviceLocal = 1, MemHostVisible = 2, MemHostCoherent = 4;
    public const uint StageTop = 1, StageFragment = 0x80, StageEarlyFrag = 0x100, StageColorOut = 0x400, StageTransfer = 0x1000, StageHost = 0x4000;
    public const uint AccShaderRead = 0x20, AccColorWrite = 0x100, AccDepthWrite = 0x400, AccTransferRead = 0x800, AccTransferWrite = 0x1000, AccHostRead = 0x2000;
    public const uint ExternalSubpass = 0xFFFFFFFF, QueueIgnored = 0xFFFFFFFF;

    // ---- estructuras ----
    [StructLayout(LayoutKind.Sequential)] public struct ApplicationInfo { public uint sType; public void* pNext; public byte* pAppName; public uint appVersion; public byte* pEngineName; public uint engineVersion, apiVersion; }
    [StructLayout(LayoutKind.Sequential)] public struct InstanceCreateInfo { public uint sType; public void* pNext; public uint flags; public ApplicationInfo* pApp; public uint layerCount; public byte** ppLayers; public uint extCount; public byte** ppExts; }
    [StructLayout(LayoutKind.Sequential)] public struct DeviceQueueCreateInfo { public uint sType; public void* pNext; public uint flags, family, count; public float* pPriorities; }
    [StructLayout(LayoutKind.Sequential)] public struct DeviceCreateInfo { public uint sType; public void* pNext; public uint flags, queueCount; public DeviceQueueCreateInfo* pQueues; public uint layerCount; public byte** ppLayers; public uint extCount; public byte** ppExts; public void* pFeatures; }
    [StructLayout(LayoutKind.Sequential)] public struct ImageCreateInfo { public uint sType; public void* pNext; public uint flags, imageType, format, w, h, d, mips, layers, samples, tiling, usage, sharing, qfCount; public uint* pQf; public uint initialLayout; }
    [StructLayout(LayoutKind.Sequential)] public struct MemoryRequirements { public ulong size, alignment; public uint typeBits; }
    [StructLayout(LayoutKind.Sequential)] public struct MemoryAllocateInfo { public uint sType; public void* pNext; public ulong size; public uint typeIndex; }
    [StructLayout(LayoutKind.Sequential)] public struct ImageViewCreateInfo { public uint sType; public void* pNext; public uint flags; public ulong image; public uint viewType, format, swR, swG, swB, swA, aspect, baseMip, mipCount, baseLayer, layerCount; }
    [StructLayout(LayoutKind.Sequential)] public struct BufferCreateInfo { public uint sType; public void* pNext; public uint flags; public ulong size; public uint usage, sharing, qfCount; public uint* pQf; }
    [StructLayout(LayoutKind.Sequential)] public struct AttachmentDescription { public uint flags, format, samples, loadOp, storeOp, stLoadOp, stStoreOp, initialLayout, finalLayout; }
    [StructLayout(LayoutKind.Sequential)] public struct AttachmentReference { public uint attachment, layout; }
    [StructLayout(LayoutKind.Sequential)] public struct SubpassDescription { public uint flags, bindPoint, inputCount; public AttachmentReference* pInputs; public uint colorCount; public AttachmentReference* pColors; public AttachmentReference* pResolves; public AttachmentReference* pDepth; public uint preserveCount; public uint* pPreserve; }
    [StructLayout(LayoutKind.Sequential)] public struct SubpassDependency { public uint src, dst, srcStage, dstStage, srcAccess, dstAccess, flags; }
    [StructLayout(LayoutKind.Sequential)] public struct RenderPassCreateInfo { public uint sType; public void* pNext; public uint flags, attCount; public AttachmentDescription* pAtts; public uint subpassCount; public SubpassDescription* pSubpasses; public uint depCount; public SubpassDependency* pDeps; }
    [StructLayout(LayoutKind.Sequential)] public struct FramebufferCreateInfo { public uint sType; public void* pNext; public uint flags; public ulong renderPass; public uint attCount; public ulong* pAtts; public uint w, h, layers; }
    [StructLayout(LayoutKind.Sequential)] public struct ShaderModuleCreateInfo { public uint sType; public void* pNext; public uint flags; public nuint codeSize; public uint* pCode; }
    [StructLayout(LayoutKind.Sequential)] public struct DescriptorSetLayoutBinding { public uint binding, type, count, stages; public void* pSamplers; }
    [StructLayout(LayoutKind.Sequential)] public struct DescriptorSetLayoutCreateInfo { public uint sType; public void* pNext; public uint flags, count; public DescriptorSetLayoutBinding* pBindings; }
    [StructLayout(LayoutKind.Sequential)] public struct PushConstantRange { public uint stages, offset, size; }
    [StructLayout(LayoutKind.Sequential)] public struct PipelineLayoutCreateInfo { public uint sType; public void* pNext; public uint flags, setCount; public ulong* pSets; public uint pcCount; public PushConstantRange* pPcs; }
    [StructLayout(LayoutKind.Sequential)] public struct PipelineShaderStageCreateInfo { public uint sType; public void* pNext; public uint flags, stage; public ulong module; public byte* pName; public void* pSpec; }
    [StructLayout(LayoutKind.Sequential)] public struct VertexBinding { public uint binding, stride, rate; }
    [StructLayout(LayoutKind.Sequential)] public struct VertexAttribute { public uint location, binding, format, offset; }
    [StructLayout(LayoutKind.Sequential)] public struct PipelineVertexInputStateCreateInfo { public uint sType; public void* pNext; public uint flags, bindCount; public VertexBinding* pBindings; public uint attrCount; public VertexAttribute* pAttrs; }
    [StructLayout(LayoutKind.Sequential)] public struct PipelineInputAssemblyStateCreateInfo { public uint sType; public void* pNext; public uint flags, topology, restart; }
    [StructLayout(LayoutKind.Sequential)] public struct PipelineViewportStateCreateInfo { public uint sType; public void* pNext; public uint flags, vpCount; public void* pVps; public uint scCount; public void* pScs; }
    [StructLayout(LayoutKind.Sequential)] public struct PipelineRasterizationStateCreateInfo { public uint sType; public void* pNext; public uint flags, depthClamp, discard, polygon, cull, frontFace, depthBias; public float biasConst, biasClamp, biasSlope, lineWidth; }
    [StructLayout(LayoutKind.Sequential)] public struct PipelineMultisampleStateCreateInfo { public uint sType; public void* pNext; public uint flags, samples, sampleShading; public float minSampleShading; public uint* pMask; public uint alphaToCoverage, alphaToOne; }
    [StructLayout(LayoutKind.Sequential)] public struct StencilOpState { public uint fail, pass, depthFail, compare, compareMask, writeMask, reference; }
    [StructLayout(LayoutKind.Sequential)] public struct PipelineDepthStencilStateCreateInfo { public uint sType; public void* pNext; public uint flags, depthTest, depthWrite, depthCompare, boundsTest, stencilTest; public StencilOpState front, back; public float minBounds, maxBounds; }
    [StructLayout(LayoutKind.Sequential)] public struct BlendAttachmentState { public uint enable, srcColor, dstColor, colorOp, srcAlpha, dstAlpha, alphaOp, writeMask; }
    [StructLayout(LayoutKind.Sequential)] public struct PipelineColorBlendStateCreateInfo { public uint sType; public void* pNext; public uint flags, logicOpEnable, logicOp, attCount; public BlendAttachmentState* pAtts; public float c0, c1, c2, c3; }
    [StructLayout(LayoutKind.Sequential)] public struct PipelineDynamicStateCreateInfo { public uint sType; public void* pNext; public uint flags, count; public uint* pStates; }
    [StructLayout(LayoutKind.Sequential)] public struct GraphicsPipelineCreateInfo { public uint sType; public void* pNext; public uint flags, stageCount; public PipelineShaderStageCreateInfo* pStages; public PipelineVertexInputStateCreateInfo* pVertexInput; public PipelineInputAssemblyStateCreateInfo* pInputAsm; public void* pTess; public PipelineViewportStateCreateInfo* pViewport; public PipelineRasterizationStateCreateInfo* pRaster; public PipelineMultisampleStateCreateInfo* pMulti; public PipelineDepthStencilStateCreateInfo* pDepth; public PipelineColorBlendStateCreateInfo* pBlend; public PipelineDynamicStateCreateInfo* pDynamic; public ulong layout, renderPass; public uint subpass; public ulong basePipeline; public int baseIndex; }
    [StructLayout(LayoutKind.Sequential)] public struct SamplerCreateInfo { public uint sType; public void* pNext; public uint flags, mag, min, mipMode, addrU, addrV, addrW; public float lodBias; public uint anisotropy; public float maxAniso; public uint compare, compareOp; public float minLod, maxLod; public uint border, unnormalized; }
    [StructLayout(LayoutKind.Sequential)] public struct DescriptorPoolSize { public uint type, count; }
    [StructLayout(LayoutKind.Sequential)] public struct DescriptorPoolCreateInfo { public uint sType; public void* pNext; public uint flags, maxSets, sizeCount; public DescriptorPoolSize* pSizes; }
    [StructLayout(LayoutKind.Sequential)] public struct DescriptorSetAllocateInfo { public uint sType; public void* pNext; public ulong pool; public uint count; public ulong* pLayouts; }
    [StructLayout(LayoutKind.Sequential)] public struct DescriptorBufferInfo { public ulong buffer, offset, range; }
    [StructLayout(LayoutKind.Sequential)] public struct DescriptorImageInfo { public ulong sampler, view; public uint layout; }
    [StructLayout(LayoutKind.Sequential)] public struct WriteDescriptorSet { public uint sType; public void* pNext; public ulong set; public uint binding, element, count, type; public DescriptorImageInfo* pImage; public void* pBuffer; public void* pTexel; }
    [StructLayout(LayoutKind.Sequential)] public struct CommandPoolCreateInfo { public uint sType; public void* pNext; public uint flags, family; }
    [StructLayout(LayoutKind.Sequential)] public struct CommandBufferAllocateInfo { public uint sType; public void* pNext; public ulong pool; public uint level, count; }
    [StructLayout(LayoutKind.Sequential)] public struct CommandBufferBeginInfo { public uint sType; public void* pNext; public uint flags; public void* pInherit; }
    [StructLayout(LayoutKind.Sequential)] public struct FenceCreateInfo { public uint sType; public void* pNext; public uint flags; }
    [StructLayout(LayoutKind.Sequential)] public struct SubmitInfo { public uint sType; public void* pNext; public uint waitCount; public ulong* pWait; public uint* pWaitStage; public uint cmdCount; public nint* pCmds; public uint signalCount; public ulong* pSignal; }
    [StructLayout(LayoutKind.Sequential)] public struct ClearValue { public float a, b, c, d; }
    [StructLayout(LayoutKind.Sequential)] public struct RenderPassBeginInfo { public uint sType; public void* pNext; public ulong renderPass, framebuffer; public int x, y; public uint w, h, clearCount; public ClearValue* pClears; }
    [StructLayout(LayoutKind.Sequential)] public struct Viewport { public float x, y, w, h, minD, maxD; }
    [StructLayout(LayoutKind.Sequential)] public struct Rect2D { public int x, y; public uint w, h; }
    [StructLayout(LayoutKind.Sequential)] public struct SubresourceLayers { public uint aspect, mip, baseLayer, layerCount; }
    [StructLayout(LayoutKind.Sequential)] public struct BufferImageCopy { public ulong bufferOffset; public uint rowLength, imageHeight; public SubresourceLayers sub; public int x, y, z; public uint w, h, d; }
    [StructLayout(LayoutKind.Sequential)] public struct ImageMemoryBarrier { public uint sType; public void* pNext; public uint srcAccess, dstAccess, oldLayout, newLayout, srcQf, dstQf; public ulong image; public uint aspect, baseMip, mipCount, baseLayer, layerCount; }
    [StructLayout(LayoutKind.Sequential)] public struct BufferMemoryBarrier { public uint sType; public void* pNext; public uint srcAccess, dstAccess, srcQf, dstQf; public ulong buffer, offset, size; }
    [StructLayout(LayoutKind.Sequential)] public struct ImageBlit { public SubresourceLayers src; public int sx0, sy0, sz0, sx1, sy1, sz1; public SubresourceLayers dst; public int dx0, dy0, dz0, dx1, dy1, dz1; }
    [StructLayout(LayoutKind.Sequential)] public struct ImageFormatProperties { public uint w, h, d, maxMips, maxLayers, sampleCounts; public ulong maxResource; }

    // ---- funciones ----
    [DllImport(Lib)] public static extern int vkCreateInstance(InstanceCreateInfo* info, void* alloc, nint* instance);
    [DllImport(Lib)] public static extern void vkDestroyInstance(nint instance, void* alloc);
    [DllImport(Lib)] public static extern int vkEnumeratePhysicalDevices(nint instance, uint* count, nint* devices);
    [DllImport(Lib)] public static extern void vkGetPhysicalDeviceProperties(nint pd, byte* props);
    [DllImport(Lib)] public static extern void vkGetPhysicalDeviceQueueFamilyProperties(nint pd, uint* count, byte* props);
    [DllImport(Lib)] public static extern void vkGetPhysicalDeviceMemoryProperties(nint pd, byte* props);
    [DllImport(Lib)] public static extern int vkGetPhysicalDeviceImageFormatProperties(nint pd, uint format, uint type, uint tiling, uint usage, uint flags, ImageFormatProperties* props);
    [DllImport(Lib)] public static extern int vkCreateDevice(nint pd, DeviceCreateInfo* info, void* alloc, nint* device);
    [DllImport(Lib)] public static extern void vkDestroyDevice(nint device, void* alloc);
    [DllImport(Lib)] public static extern void vkGetDeviceQueue(nint device, uint family, uint index, nint* queue);
    [DllImport(Lib)] public static extern int vkDeviceWaitIdle(nint device);
    [DllImport(Lib)] public static extern int vkQueueWaitIdle(nint queue);
    [DllImport(Lib)] public static extern int vkQueueSubmit(nint queue, uint count, SubmitInfo* submits, ulong fence);
    [DllImport(Lib)] public static extern int vkCreateCommandPool(nint device, CommandPoolCreateInfo* info, void* alloc, ulong* pool);
    [DllImport(Lib)] public static extern int vkAllocateCommandBuffers(nint device, CommandBufferAllocateInfo* info, nint* cmds);
    [DllImport(Lib)] public static extern int vkBeginCommandBuffer(nint cmd, CommandBufferBeginInfo* info);
    [DllImport(Lib)] public static extern int vkEndCommandBuffer(nint cmd);
    [DllImport(Lib)] public static extern int vkResetCommandBuffer(nint cmd, uint flags);
    [DllImport(Lib)] public static extern int vkCreateFence(nint device, FenceCreateInfo* info, void* alloc, ulong* fence);
    [DllImport(Lib)] public static extern int vkWaitForFences(nint device, uint count, ulong* fences, uint waitAll, ulong timeout);
    [DllImport(Lib)] public static extern int vkResetFences(nint device, uint count, ulong* fences);
    [DllImport(Lib)] public static extern int vkCreateImage(nint device, ImageCreateInfo* info, void* alloc, ulong* image);
    [DllImport(Lib)] public static extern void vkGetImageMemoryRequirements(nint device, ulong image, MemoryRequirements* req);
    [DllImport(Lib)] public static extern int vkAllocateMemory(nint device, MemoryAllocateInfo* info, void* alloc, ulong* memory);
    [DllImport(Lib)] public static extern int vkBindImageMemory(nint device, ulong image, ulong memory, ulong offset);
    [DllImport(Lib)] public static extern int vkCreateImageView(nint device, ImageViewCreateInfo* info, void* alloc, ulong* view);
    [DllImport(Lib)] public static extern int vkCreateBuffer(nint device, BufferCreateInfo* info, void* alloc, ulong* buffer);
    [DllImport(Lib)] public static extern void vkGetBufferMemoryRequirements(nint device, ulong buffer, MemoryRequirements* req);
    [DllImport(Lib)] public static extern int vkBindBufferMemory(nint device, ulong buffer, ulong memory, ulong offset);
    [DllImport(Lib)] public static extern int vkMapMemory(nint device, ulong memory, ulong offset, ulong size, uint flags, void** data);
    [DllImport(Lib)] public static extern int vkCreateRenderPass(nint device, RenderPassCreateInfo* info, void* alloc, ulong* pass);
    [DllImport(Lib)] public static extern int vkCreateFramebuffer(nint device, FramebufferCreateInfo* info, void* alloc, ulong* fb);
    [DllImport(Lib)] public static extern int vkCreateShaderModule(nint device, ShaderModuleCreateInfo* info, void* alloc, ulong* module);
    [DllImport(Lib)] public static extern int vkCreateDescriptorSetLayout(nint device, DescriptorSetLayoutCreateInfo* info, void* alloc, ulong* layout);
    [DllImport(Lib)] public static extern int vkCreatePipelineLayout(nint device, PipelineLayoutCreateInfo* info, void* alloc, ulong* layout);
    [DllImport(Lib)] public static extern int vkCreateGraphicsPipelines(nint device, ulong cache, uint count, GraphicsPipelineCreateInfo* infos, void* alloc, ulong* pipelines);
    [DllImport(Lib)] public static extern int vkCreateSampler(nint device, SamplerCreateInfo* info, void* alloc, ulong* sampler);
    [DllImport(Lib)] public static extern int vkCreateDescriptorPool(nint device, DescriptorPoolCreateInfo* info, void* alloc, ulong* pool);
    [DllImport(Lib)] public static extern int vkAllocateDescriptorSets(nint device, DescriptorSetAllocateInfo* info, ulong* sets);
    [DllImport(Lib)] public static extern void vkUpdateDescriptorSets(nint device, uint writeCount, WriteDescriptorSet* writes, uint copyCount, void* copies);
    [DllImport(Lib)] public static extern void vkCmdBeginRenderPass(nint cmd, RenderPassBeginInfo* info, uint contents);
    [DllImport(Lib)] public static extern void vkCmdEndRenderPass(nint cmd);
    [DllImport(Lib)] public static extern void vkCmdBindPipeline(nint cmd, uint bindPoint, ulong pipeline);
    [DllImport(Lib)] public static extern void vkCmdBindDescriptorSets(nint cmd, uint bindPoint, ulong layout, uint first, uint count, ulong* sets, uint dynCount, uint* dyn);
    [DllImport(Lib)] public static extern void vkCmdPushConstants(nint cmd, ulong layout, uint stages, uint offset, uint size, void* data);
    [DllImport(Lib)] public static extern void vkCmdBindVertexBuffers(nint cmd, uint first, uint count, ulong* buffers, ulong* offsets);
    [DllImport(Lib)] public static extern void vkCmdBindIndexBuffer(nint cmd, ulong buffer, ulong offset, uint type);
    [DllImport(Lib)] public static extern void vkCmdDrawIndexed(nint cmd, uint indexCount, uint instanceCount, uint firstIndex, int vertexOffset, uint firstInstance);
    [DllImport(Lib)] public static extern void vkCmdSetViewport(nint cmd, uint first, uint count, Viewport* viewports);
    [DllImport(Lib)] public static extern void vkCmdSetScissor(nint cmd, uint first, uint count, Rect2D* scissors);
    [DllImport(Lib)] public static extern void vkCmdPipelineBarrier(nint cmd, uint srcStage, uint dstStage, uint depFlags, uint memCount, void* mem, uint bufCount, BufferMemoryBarrier* buf, uint imgCount, ImageMemoryBarrier* img);
    [DllImport(Lib)] public static extern void vkCmdCopyBufferToImage(nint cmd, ulong buffer, ulong image, uint layout, uint count, BufferImageCopy* regions);
    [DllImport(Lib)] public static extern void vkCmdCopyImageToBuffer(nint cmd, ulong image, uint layout, ulong buffer, uint count, BufferImageCopy* regions);
    [DllImport(Lib)] public static extern void vkCmdBlitImage(nint cmd, ulong src, uint srcLayout, ulong dst, uint dstLayout, uint count, ImageBlit* regions, uint filter);

    public static void Check(int result, string what)
    {
        if (result < 0) throw new InvalidOperationException($"Vulkan: {what} falló ({result}).");
    }
}
