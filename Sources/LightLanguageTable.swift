import AppKit
import SwiftUI

struct HarborLanguageRow: Equatable {
    let id: String
    let key: String
    let source: String
    let translation: String
}

struct HarborLanguageTable: NSViewRepresentable {
    let rows: [HarborLanguageRow]
    @Binding var selected: String?

    func makeCoordinator() -> Coordinator { Coordinator(selected: $selected) }

    func makeNSView(context: Context) -> NSScrollView {
        let table = NSTableView()
        let specifications: [(String, String, CGFloat)] = [
            ("key", "语言键", 160), ("source", "原文", 235), ("translation", "中文", 250)
        ]
        for (name, title, width) in specifications {
            let column = NSTableColumn(identifier: NSUserInterfaceItemIdentifier(name))
            column.title = title
            column.width = width
            column.minWidth = 100
            column.resizingMask = [.autoresizingMask, .userResizingMask]
            table.addTableColumn(column)
        }
        table.headerView = NSTableHeaderView()
        table.rowHeight = 37
        table.allowsMultipleSelection = false
        table.allowsEmptySelection = true
        table.columnAutoresizingStyle = .uniformColumnAutoresizingStyle
        table.delegate = context.coordinator
        table.dataSource = context.coordinator
        table.setAccessibilityLabel("语言条目")
        let scroll = NSScrollView()
        scroll.hasVerticalScroller = true
        scroll.hasHorizontalScroller = true
        scroll.documentView = table
        return scroll
    }

    func updateNSView(_ view: NSScrollView, context: Context) {
        guard let table = view.documentView as? NSTableView else { return }
        let coordinator = context.coordinator
        coordinator.selection = $selected
        coordinator.updating = true
        defer { coordinator.updating = false }
        if rows != coordinator.rows {
            coordinator.rows = rows
            table.reloadData()
        }
        let chosenIndex = selected.flatMap { id in rows.firstIndex { $0.id == id } }
        if let chosenIndex, table.selectedRow != chosenIndex {
            table.selectRowIndexes(IndexSet(integer: chosenIndex), byExtendingSelection: false)
        } else if chosenIndex == nil, table.selectedRow >= 0 {
            table.deselectAll(nil)
        }
    }

    final class Coordinator: NSObject, NSTableViewDataSource, NSTableViewDelegate {
        var rows: [HarborLanguageRow] = []
        var selection: Binding<String?>
        var updating = false
        init(selected: Binding<String?>) { selection = selected }

        func numberOfRows(in tableView: NSTableView) -> Int { rows.count }
        func tableViewSelectionDidChange(_ notification: Notification) {
            guard !updating, let table = notification.object as? NSTableView else { return }
            let row = table.selectedRow
            selection.wrappedValue = rows.indices.contains(row) ? rows[row].id : nil
        }
        func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
            guard let identifier = tableColumn?.identifier, rows.indices.contains(row) else { return nil }
            let cell = tableView.makeView(withIdentifier: identifier, owner: nil) as? NSTextField
                ?? NSTextField(wrappingLabelWithString: "")
            cell.identifier = identifier
            cell.lineBreakMode = .byTruncatingTail
            cell.maximumNumberOfLines = identifier.rawValue == "key" ? 1 : 2
            let entry = rows[row]
            switch identifier.rawValue {
            case "key":
                cell.font = .monospacedSystemFont(ofSize: 10, weight: .regular)
                cell.stringValue = entry.key
            case "source":
                cell.font = .systemFont(ofSize: 11)
                cell.stringValue = entry.source
            default:
                cell.font = .systemFont(ofSize: 11)
                cell.stringValue = entry.translation.isEmpty ? "待翻译" : entry.translation
            }
            cell.textColor = identifier.rawValue == "translation" && entry.translation.isEmpty ? .secondaryLabelColor : .labelColor
            return cell
        }
    }
}
