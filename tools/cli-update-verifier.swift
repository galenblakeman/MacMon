import Foundation
import CryptoKit

do {
    guard CommandLine.arguments.count == 4,
          let key = Data(base64Encoded: CommandLine.arguments[1]), key.count == 32,
          let signature = Data(base64Encoded: CommandLine.arguments[2]), signature.count == 64 else {
        throw NSError(domain: "MacMon.Cli", code: 1)
    }
    let file = URL(fileURLWithPath: CommandLine.arguments[3])
    let size = try file.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? Int.max
    guard size <= 65536 else { throw NSError(domain: "MacMon.Cli", code: 2) }
    let data = try Data(contentsOf: file)
    let verifier = try Curve25519.Signing.PublicKey(rawRepresentation: key)
    guard verifier.isValidSignature(signature, for: data) else { throw NSError(domain: "MacMon.Cli", code: 3) }
} catch { exit(1) }
