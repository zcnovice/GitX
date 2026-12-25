import Foundation

// One request per process. Input is Git's raw UTF-8 output, never a shell command.
// Keep the wire types separate from the models compiled into the Mac app.
struct Line: Encodable {
    let kind: String
    let text: String
    var old: Int?
    var new: Int?
}

func diff(_ raw: String) -> [Line] {
    let text = raw.replacingOccurrences(of: "\r\n", with: "\n")
    let files = DiffParser.parse(diffText: text)
    var rows: [Line] = []
    for file in files {
        rows.append(Line(kind: "file", text: file.newPath))
        if file.isTruncated {
            rows.append(Line(kind: "truncated", text: "…"))
        }
        if file.hunks.isEmpty {
            // Binary, mode-only changes and renames have no ordinary hunks.
            rows += file.rawText.split(separator: "\n").map { Line(kind: "meta", text: String($0)) }
        }
        for hunk in file.hunks {
            rows.append(Line(kind: "hunk", text: hunk.header))
            for line in hunk.lines {
                rows.append(Line(kind: line.kind.rawValue, text: line.content,
                                 old: line.oldLineNumber, new: line.newLineNumber))
            }
        }
    }
    if rows.isEmpty {
        rows = text.split(separator: "\n").map { Line(kind: "meta", text: String($0)) }
    }
    return rows
}

struct Edge: Encodable {
    let from: Int
    let to: Int
    let color: Int

    init(_ edge: GraphEdge) {
        from = edge.fromLane
        to = edge.toLane
        color = edge.colorIndex
    }
}

struct HistoryRow: Encodable {
    let hash: String
    let shortHash: String
    let subject: String
    let author: String
    let timestamp: Int64
    let lane: Int
    let color: Int
    let incoming: [Edge]
    let outgoing: [Edge]
    let through: [Edge]
    let refs: [String]
}

enum BridgeError: Error { case invalidRequest, malformedHistory }

func history(_ raw: String) throws -> [HistoryRow] {
    guard !raw.isEmpty else { return [] }
    var fields = raw.components(separatedBy: "\0")
    guard fields.removeLast().isEmpty, fields.count.isMultiple(of: 7) else {
        throw BridgeError.malformedHistory
    }
    var refsByHash: [String: [String]] = [:]
    let commits = try stride(from: 0, to: fields.count, by: 7).map { i in
        guard let time = TimeInterval(fields[i + 4]), time.isFinite,
              abs(time) < 1e15 else { throw BridgeError.malformedHistory }
        let refs = fields[i + 6]
            .split(separator: ",")
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }
        if !refs.isEmpty { refsByHash[fields[i]] = refs }
        return GitCommit(
            hash: fields[i], shortHash: fields[i + 1],
            parents: fields[i + 2].split(separator: " ").map(String.init),
            authorName: fields[i + 3], authorEmail: "",
            authorDate: Date(timeIntervalSince1970: time),
            subject: fields[i + 5], body: "", refs: []
        )
    }
    return CommitGraphLayout.build(commits: commits).map { row in
        HistoryRow(hash: row.commit.hash, shortHash: row.commit.shortHash,
                   subject: row.commit.subject, author: row.commit.authorName,
                   timestamp: Int64(row.commit.authorDate.timeIntervalSince1970),
                   lane: row.lane, color: row.colorIndex,
                   incoming: row.incomingEdges.map(Edge.init),
                   outgoing: row.outgoingEdges.map(Edge.init),
                   through: row.passThroughEdges.map(Edge.init),
                   refs: refsByHash[row.commit.hash] ?? [])
    }
}

do {
    let input = String(decoding: FileHandle.standardInput.readDataToEndOfFile(), as: UTF8.self)
    let output: Data
    switch CommandLine.arguments.dropFirst().first {
    case "history": output = try JSONEncoder().encode(history(input))
    case "diff": output = try JSONEncoder().encode(diff(input))
    default: throw BridgeError.invalidRequest
    }
    FileHandle.standardOutput.write(output)
} catch {
    FileHandle.standardError.write(Data("GitXBridge: \(error)\n".utf8))
    exit(1)
}
