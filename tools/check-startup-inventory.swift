import Foundation

@main struct StartupInventoryChecks {
    static func main() throws {
        func entry(_ plist: [String: Any], _ format: PropertyListSerialization.PropertyListFormat = .xml) throws -> [String: String]? {
            let data = try PropertyListSerialization.data(fromPropertyList: plist, format: format, options: 0)
            return startupLaunchEntry(data, path: "/Library/LaunchAgents/test.plist", kind: "Launch agent", scope: "All users")
        }
        for format in [PropertyListSerialization.PropertyListFormat.xml, .binary] {
            let launch = try entry(["Label": "test", "ProgramArguments": ["/Applications/My App.app/Contents/MacOS/My App", "$(touch /tmp/never)"], "RunAtLoad": true], format)
            precondition(launch?["Name"] == "My App" && launch?["State"] == "Configured" && launch?["Trigger"] == "At load")
            precondition(launch?["Target"] == "/Applications/My App.app/Contents/MacOS/My App")
            let disabled = try entry(["Label": "test", "Disabled": true, "Program": "/bin/true", "KeepAlive": ["SuccessfulExit": false]], format)
            precondition(disabled?["State"] == "Disabled in plist" && disabled?["Trigger"] == "Keep alive / conditions")
            let demand = try entry(["Label": "test", "RunAtLoad": false, "Disabled": false], format)
            precondition(demand?["Trigger"] == "On demand / conditions" && demand?["Target"] == "")
            let scheduled = try entry(["Label": "test", "StartCalendarInterval": ["Hour": 12]], format)
            precondition(scheduled?["Trigger"] == "Scheduled")
            let invalid = try entry(["Program": "/bin/true"], format)
            precondition(invalid == nil)
        }
        precondition(startupLaunchEntry(Data("invalid".utf8), path: "test", kind: "Launch daemon", scope: "System") == nil)
        precondition(startupLaunchEntry(Data(repeating: 0, count: 1_048_577), path: "test", kind: "Launch daemon", scope: "System") == nil)
        print("Startup inventory: XML/binary plists, triggers, disabled state, paths and malformed/bounded inputs passed.")
    }
}
