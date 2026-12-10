import Foundation
import CoreServices
import ServiceManagement

// LSSharedFileList remains the read-only source for legacy session login items.
// Modern third-party SMAppService registrations have no public enumeration API.
// Never resolve volumes or display authentication UI while reading this list.
@available(macOS, deprecated: 10.11)
private func sessionLoginItems(_ warnings: inout [String]) -> [[String: String]] {
    guard let list = LSSharedFileListCreate(nil, kLSSharedFileListSessionLoginItems.takeUnretainedValue(), nil)?.takeRetainedValue() else {
        warnings.append("Login item list unavailable."); return []
    }
    var seed: UInt32 = 0
    guard let snapshot = LSSharedFileListCopySnapshot(list, &seed)?.takeRetainedValue(),
          let items = snapshot as? [LSSharedFileListItem] else {
        warnings.append("Login item list unavailable."); return []
    }
    var rows = [[String: String]]()
    for item in items.prefix(10000) {
        var error: Unmanaged<CFError>?
        // kLSSharedFileListNoUserInteraction | kLSSharedFileListDoNotMountVolumes
        let url = LSSharedFileListItemCopyResolvedURL(item, 3, &error)?.takeRetainedValue() as URL?
        let name = LSSharedFileListItemCopyDisplayName(item).takeRetainedValue() as String
        if let failure = error { _ = failure.takeRetainedValue() }
        rows.append(["Name": name, "Label": "", "Kind": "Login item", "Scope": "Current user",
                     "State": url == nil ? "Location unavailable" : "Registered", "Trigger": "At login",
                     "Path": url?.isFileURL == true ? url!.path : "", "Target": url?.absoluteString ?? ""])
    }
    if items.count > 10000 { warnings.append("Inventory limit reached.") }
    return rows
}

// Parse both XML and binary plists without executing or expanding their commands.
func startupLaunchEntry(_ data: Data, path: String, kind: String, scope: String) -> [String: String]? {
    guard data.count <= 1_048_576,
          let plist = (try? PropertyListSerialization.propertyList(from: data, options: [], format: nil)) as? [String: Any],
          let label = plist["Label"] as? String, !label.isEmpty else { return nil }
    let arguments = plist["ProgramArguments"] as? [String] ?? []
    let target = plist["Program"] as? String ?? arguments.first ?? ""
    let disabled = (plist["Disabled"] as? NSNumber)?.boolValue == true
    let atLoad = (plist["RunAtLoad"] as? NSNumber)?.boolValue == true
    let keepAlive = (plist["KeepAlive"] as? NSNumber)?.boolValue == true || plist["KeepAlive"] is [String: Any]
    let scheduled = plist["StartInterval"] != nil || plist["StartCalendarInterval"] != nil
    let trigger = keepAlive ? "Keep alive / conditions" : atLoad ? "At load" : scheduled ? "Scheduled" : "On demand / conditions"
    let appName = target.range(of: ".app/").map { String(target[..<$0.lowerBound]).components(separatedBy: "/").last ?? label }
    return ["Name": appName ?? label, "Label": label, "Kind": kind, "Scope": scope,
            "State": disabled ? "Disabled in plist" : "Configured", "Trigger": trigger, "Path": path, "Target": target]
}

private func startupInventoryData() -> Data? {
    var warnings = [String]()
    var rows = sessionLoginItems(&warnings)
    let fm = FileManager.default
    let home = fm.homeDirectoryForCurrentUser.path
    let sources = [(home + "/Library/LaunchAgents", "Launch agent", "Current user"),
                   ("/Library/LaunchAgents", "Launch agent", "All users"),
                   ("/Library/LaunchDaemons", "Launch daemon", "System"),
                   ("/System/Library/LaunchAgents", "Launch agent", "All users"),
                   ("/System/Library/LaunchDaemons", "Launch daemon", "System")]
    for (directory, kind, scope) in sources {
        do {
            let files = try fm.contentsOfDirectory(at: URL(fileURLWithPath: directory), includingPropertiesForKeys: [.fileSizeKey], options: [.skipsHiddenFiles])
            for file in files.sorted(by: { $0.path < $1.path }) where file.pathExtension == "plist" {
                guard rows.count < 10000 else { warnings.append("Inventory limit reached."); break }
                do {
                    let size = try file.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? Int.max
                    guard size <= 1_048_576 else { warnings.append(file.path); continue }
                    let handle = try FileHandle(forReadingFrom: file)
                    defer { try? handle.close() }
                    let data = try handle.read(upToCount: 1_048_577) ?? Data()
                    guard let entry = startupLaunchEntry(data, path: file.path, kind: kind, scope: scope) else {
                        warnings.append(file.path); continue
                    }
                    rows.append(entry)
                } catch { warnings.append(file.path) }
            }
        } catch {
            if (error as NSError).code != NSFileReadNoSuchFileError { warnings.append(directory) }
        }
    }
    return try? JSONSerialization.data(withJSONObject: ["Items": rows, "Warnings": warnings])
}

@_cdecl("macmon_startup_inventory")
public func readStartupInventory() -> UnsafeMutablePointer<CChar>? {
    guard let data = startupInventoryData(), let text = String(data: data, encoding: .utf8) else { return nil }
    return strdup(text)
}

@_cdecl("macmon_free_startup_inventory")
public func freeStartupInventory(_ pointer: UnsafeMutablePointer<CChar>?) { free(pointer) }
