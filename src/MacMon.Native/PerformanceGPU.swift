import Foundation
import Metal

private struct PerformanceGPUState {
    let queue: MTLCommandQueue
    let shader: MTLComputePipelineState
    let texturePipeline: MTLComputePipelineState
    let geometry: MTLRenderPipelineState
    let output: MTLBuffer
    let texture: MTLTexture
    let target: MTLTexture
    let readback: MTLBuffer
}
private var performanceGPU: PerformanceGPUState?

@_cdecl("macmon_perf_gpu_start")
public func perfGPUStart(_ identity: UnsafePointer<CChar>) -> Int32 {
    performanceGPU = nil
    let id = String(cString: identity)
    guard let device = MTLCopyAllDevices().first(where: { String($0.registryID) == id }),
          let queue = device.makeCommandQueue() else { return -1 }
    let source = """
    #include <metal_stdlib>
    using namespace metal;
    kernel void macmon_shader(device float *out [[buffer(0)]], uint id [[thread_position_in_grid]]) {
        float x = float(id + 1) * 0.000001f;
        for (uint n = 0; n < 256; n++) { x = sin(x) * 0.99f + cos(x * 0.7f); }
        out[id] = x;
    }
    kernel void macmon_texture(device float *out [[buffer(0)]], texture2d<float> image [[texture(0)]],
                               uint id [[thread_position_in_grid]]) {
        constexpr sampler s(coord::normalized, address::repeat, filter::linear);
        float2 uv = float2(float(id % 1024), float(id / 1024)) / 1024.0f;
        float value = 0.0f;
        for (uint n = 0; n < 64; n++) {
            float4 pixel = image.sample(s, uv);
            value += dot(pixel, float4(0.1f, 0.2f, 0.3f, 0.4f));
            uv = fract(uv * float2(1.31f, 1.73f) + pixel.rg * 0.23f);
        }
        out[id] = value;
    }
    struct GeometryVertex { float4 position [[position]]; float4 color; };
    vertex GeometryVertex macmon_vertex(uint id [[vertex_id]]) {
        uint triangle = id / 3;
        uint corner = id % 3;
        float2 origin = float2(float(triangle % 64), float((triangle / 64) % 64)) / 32.0f - 1.0f;
        float2 offset = corner == 1 ? float2(1.0f / 32.0f, 0) : corner == 2 ? float2(0, 1.0f / 32.0f) : float2(0);
        GeometryVertex v;
        v.position = float4(origin + offset, float(triangle % 16) * 0.01f, 1);
        v.color = float4(float(triangle % 251) / 251.0f, 0.3f, 0.7f, 1);
        return v;
    }
    fragment float4 macmon_fragment(GeometryVertex in [[stage_in]]) { return in.color; }
    """
    do {
        let library = try device.makeLibrary(source: source, options: nil)
        guard let shader = library.makeFunction(name: "macmon_shader"),
              let textureFunction = library.makeFunction(name: "macmon_texture"),
              let vertex = library.makeFunction(name: "macmon_vertex"),
              let fragment = library.makeFunction(name: "macmon_fragment"),
              let output = device.makeBuffer(length: 262144 * MemoryLayout<Float>.size, options: .storageModeShared) else { return -2 }
        let render = MTLRenderPipelineDescriptor()
        render.vertexFunction = vertex; render.fragmentFunction = fragment
        render.colorAttachments[0].pixelFormat = .rgba8Unorm
        let textureDescriptor = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .rgba8Unorm, width: 1024, height: 1024, mipmapped: false)
        textureDescriptor.usage = .shaderRead
        // Use Metal's default CPU-accessible texture storage: Apple and Intel differ.
        guard let texture = device.makeTexture(descriptor: textureDescriptor) else { return -2 }
        var pixels = [UInt32](repeating: 0, count: 1024 * 1024)
        var seed: UInt32 = 527
        for i in pixels.indices { seed = seed &* 1664525 &+ 1013904223; pixels[i] = seed | 0xff000000 }
        pixels.withUnsafeBytes { bytes in
            texture.replace(region: MTLRegionMake2D(0, 0, 1024, 1024), mipmapLevel: 0, withBytes: bytes.baseAddress!, bytesPerRow: 4096)
        }
        let targetDescriptor = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .rgba8Unorm, width: 1024, height: 1024, mipmapped: false)
        targetDescriptor.storageMode = .private; targetDescriptor.usage = .renderTarget
        guard let target = device.makeTexture(descriptor: targetDescriptor),
              let readback = device.makeBuffer(length: 1024 * 1024 * 4, options: .storageModeShared) else { return -2 }
        performanceGPU = PerformanceGPUState(queue: queue,
            shader: try device.makeComputePipelineState(function: shader),
            texturePipeline: try device.makeComputePipelineState(function: textureFunction),
            geometry: try device.makeRenderPipelineState(descriptor: render),
            output: output, texture: texture, target: target, readback: readback)
        return 0
    } catch { return -3 }
}

@_cdecl("macmon_perf_gpu_batch")
public func perfGPUBatch(_ phase: Int32) -> Double {
    guard let state = performanceGPU, let command = state.queue.makeCommandBuffer() else { return -1 }
    if phase == 1 {
        let pass = MTLRenderPassDescriptor()
        pass.colorAttachments[0].texture = state.target
        pass.colorAttachments[0].loadAction = .clear; pass.colorAttachments[0].storeAction = .store
        pass.colorAttachments[0].clearColor = MTLClearColorMake(0, 0, 0, 1)
        guard let encoder = command.makeRenderCommandEncoder(descriptor: pass) else { return -1 }
        encoder.setRenderPipelineState(state.geometry)
        encoder.drawPrimitives(type: .triangle, vertexStart: 0, vertexCount: 1572864)
        encoder.endEncoding()
    } else if phase == 0 || phase == 2 {
        guard let encoder = command.makeComputeCommandEncoder() else { return -1 }
        let pipeline = phase == 0 ? state.shader : state.texturePipeline
        encoder.setComputePipelineState(pipeline)
        encoder.setBuffer(state.output, offset: 0, index: 0)
        if phase == 2 { encoder.setTexture(state.texture, index: 0) }
        encoder.dispatchThreads(MTLSize(width: phase == 0 ? 262144 : 65536, height: 1, depth: 1), threadsPerThreadgroup: MTLSize(width: min(256, pipeline.maxTotalThreadsPerThreadgroup), height: 1, depth: 1))
        encoder.endEncoding()
    } else { return -1 }
    command.commit(); command.waitUntilCompleted()
    guard command.status == .completed else { return -1 }
    return max(0, command.gpuEndTime - command.gpuStartTime)
}

// Called only on the workload thread after a completed batch. Preview commands are
// never counted as workload batches or GPU execution time. No UI work runs here.
@_cdecl("macmon_perf_gpu_preview")
public func perfGPUPreview(_ phase: Int32, _ rgba: UnsafeMutablePointer<UInt8>, _ capacity: Int32) -> Int32 {
    guard let state = performanceGPU, capacity == 96 * 64 * 4, (0...2).contains(phase) else { return -1 }
    if phase == 1 {
        guard let command = state.queue.makeCommandBuffer(), let blit = command.makeBlitCommandEncoder() else { return -1 }
        blit.copy(from: state.target, sourceSlice: 0, sourceLevel: 0,
                  sourceOrigin: MTLOrigin(x: 0, y: 0, z: 0), sourceSize: MTLSize(width: 1024, height: 1024, depth: 1),
                  to: state.readback, destinationOffset: 0, destinationBytesPerRow: 4096, destinationBytesPerImage: 1024 * 4096)
        blit.endEncoding(); command.commit(); command.waitUntilCompleted()
        guard command.status == .completed else { return -1 }
    }
    for y in 0..<64 {
        for x in 0..<96 {
            let destination = (y * 96 + x) * 4
            if phase == 1 {
                let source = ((y * 1024 + 512) / 64 * 1024 + (x * 1024 + 512) / 96) * 4
                let bytes = state.readback.contents().assumingMemoryBound(to: UInt8.self)
                for channel in 0..<3 { rgba[destination + channel] = bytes[source + channel] }
            } else {
                // A false-color view of actual completed scalar output, not a
                // synthetic scene. Shader output may converge to a uniform field.
                let count = phase == 0 ? 262144 : 65536
                let index = (y * 96 + x) * count / (96 * 64)
                let value = state.output.contents().assumingMemoryBound(to: Float.self)[index]
                let scaled = phase == 0 ? (value + 2) / 4 : value / 64
                let t = value.isFinite ? max(0, min(1, scaled)) : 0
                rgba[destination] = UInt8(t * 255)
                rgba[destination + 1] = UInt8((1 - abs(t * 2 - 1)) * 255)
                rgba[destination + 2] = UInt8((1 - t) * 255)
            }
            rgba[destination + 3] = 255
        }
    }
    return 0
}

@_cdecl("macmon_perf_gpu_stop")
public func perfGPUStop() { performanceGPU = nil }
