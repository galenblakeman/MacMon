import Foundation
import Metal
import Darwin
import IOKit.ps

private var perfActivityToken: NSObjectProtocol?

@_cdecl("macmon_perf_activity")
public func perfActivity(_ enabled: Int32) {
    if enabled == 1 && perfActivityToken == nil {
        perfActivityToken = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .idleSystemSleepDisabled], reason: "MacMon performance test")
    } else if enabled == 0, let activity = perfActivityToken {
        ProcessInfo.processInfo.endActivity(activity)
        perfActivityToken = nil
    }
}

@_cdecl("macmon_perf_thermal")
public func perfThermal() -> Int32 { Int32(ProcessInfo.processInfo.thermalState.rawValue) }

@_cdecl("macmon_perf_sleep_time")
public func perfSleepTime() -> Double {
    let continuous = mach_continuous_time()
    let awake = mach_absolute_time()
    var base = mach_timebase_info_data_t()
    guard mach_timebase_info(&base) == KERN_SUCCESS, base.denom > 0, continuous >= awake else { return 0 }
    return Double(continuous - awake) * Double(base.numer) / Double(base.denom) / 1_000_000_000
}

@_cdecl("macmon_perf_memory")
public func perfMemory() -> UInt64 {
    let host = mach_host_self()
    defer { mach_port_deallocate(mach_task_self_, host) }
    var stats = vm_statistics64()
    var count = mach_msg_type_number_t(MemoryLayout<vm_statistics64>.size / MemoryLayout<integer_t>.size)
    let result = withUnsafeMutablePointer(to: &stats) { pointer in
        pointer.withMemoryRebound(to: integer_t.self, capacity: Int(count)) {
            host_statistics64(host, HOST_VM_INFO64, $0, &count)
        }
    }
    guard result == KERN_SUCCESS else { return 0 }
    return (UInt64(stats.free_count) + UInt64(stats.inactive_count)) * UInt64(vm_kernel_page_size)
}

@_cdecl("macmon_perf_pressure")
public func perfPressure() -> Int32 {
    var level: Int32 = 0
    var size = MemoryLayout<Int32>.size
    guard sysctlbyname("kern.memorystatus_vm_pressure_level", &level, &size, nil, 0) == 0 else { return -1 }
    return level
}

@_cdecl("macmon_perf_local_path")
public func perfLocalPath(_ path: UnsafePointer<CChar>) -> Int32 {
    let url = URL(fileURLWithPath: String(cString: path), isDirectory: true).resolvingSymlinksInPath()
    let cloudRoot = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/CloudStorage").path
    let mobileRoot = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Mobile Documents").path
    var isDirectory: ObjCBool = false
    guard FileManager.default.fileExists(atPath: String(cString: path), isDirectory: &isDirectory), isDirectory.boolValue,
          !url.path.hasPrefix(cloudRoot + "/"), url.path != cloudRoot,
          !url.path.hasPrefix(mobileRoot + "/"), url.path != mobileRoot,
          let values = try? url.resourceValues(forKeys: [.volumeIsLocalKey, .volumeIsReadOnlyKey, .isDirectoryKey]),
          values.volumeIsLocal == true, values.volumeIsReadOnly == false,
          FileManager.default.isWritableFile(atPath: url.path) else { return 0 }
    return 1
}

@_cdecl("macmon_perf_available_disk")
public func perfAvailableDisk(_ path: UnsafePointer<CChar>) -> Int64 {
    guard let values = try? FileManager.default.attributesOfFileSystem(forPath: String(cString: path)),
          let bytes = values[.systemFreeSize] as? NSNumber else { return -1 }
    return bytes.int64Value
}

@_cdecl("macmon_perf_devices")
public func perfDevices() -> UnsafeMutablePointer<CChar>? {
    let devices = MTLCopyAllDevices().map { ["Id": String($0.registryID), "Name": $0.name] }
    guard let data = try? JSONSerialization.data(withJSONObject: devices), let json = String(data: data, encoding: .utf8) else { return nil }
    return strdup(json)
}

private func performanceJSON(_ object: [String: Any]) -> UnsafeMutablePointer<CChar>? {
    guard let data = try? JSONSerialization.data(withJSONObject: object), let json = String(data: data, encoding: .utf8) else { return nil }
    return strdup(json)
}

@_cdecl("macmon_perf_environment")
public func perfEnvironment() -> UnsafeMutablePointer<CChar>? {
    var size = 0
    var model = "Unavailable"
    if sysctlbyname("hw.model", nil, &size, nil, 0) == 0 && size > 0 && size < 1024 {
        var bytes = [CChar](repeating: 0, count: size)
        if sysctlbyname("hw.model", &bytes, &size, nil, 0) == 0 { model = String(cString: bytes) }
    }
    var power = "Unavailable"
    if let info = IOPSCopyPowerSourcesInfo()?.takeRetainedValue(),
       let source = IOPSGetProvidingPowerSourceType(info)?.takeUnretainedValue() { power = source as String }
    return performanceJSON(["Model": model, "PowerSource": power,
        "LowPowerMode": ProcessInfo.processInfo.isLowPowerModeEnabled, "ThermalState": ProcessInfo.processInfo.thermalState.rawValue])
}

@_cdecl("macmon_perf_disk_info")
public func perfDiskInfo(_ path: UnsafePointer<CChar>) -> UnsafeMutablePointer<CChar>? {
    let url = URL(fileURLWithPath: String(cString: path), isDirectory: true)
    guard let values = try? url.resourceValues(forKeys: [.volumeNameKey, .volumeLocalizedFormatDescriptionKey]) else { return nil }
    return performanceJSON(["Name": values.volumeName ?? "Unavailable",
        "FileSystem": values.volumeLocalizedFormatDescription ?? "Unavailable", "AvailableBytes": perfAvailableDisk(path),
        "Supported": perfLocalPath(path) == 1])
}

@_cdecl("macmon_perf_free")
public func perfFree(_ pointer: UnsafeMutableRawPointer?) { free(pointer) }
