import SwiftUI

// Drag only a short-lived view token. No address, device identity or pairing data
// is placed on the system drag pasteboard.
struct DeviceLayout: View {
    let local: String
    let remote: String
    let placement: String
    var locked = false
    var nearby: [Candidate] = []
    var pairOnly: ((Candidate) -> Void)? = nil
    let place: (ScreenEdge, Candidate?) -> Void

    private final class Drag: ObservableObject {
        let token = UUID().uuidString
        @Published var target: ScreenEdge?
    }
    @StateObject private var drag = Drag()
    private var token: String { drag.token }
    private var discovering: Bool { !nearby.isEmpty }

    @ViewBuilder private var localCard: some View {
        VStack(spacing:2) {
            Label(local, systemImage:"macbook").font(.headline).lineLimit(1)
            Text("本机").font(.caption)
        }.frame(maxWidth:.infinity).frame(height:48)
            .background(.primary.opacity(0.08), in:RoundedRectangle(cornerRadius:9))
            .help("本机 · " + local)
    }

    var body: some View {
        if locked, let side = ScreenEdge(rawValue:placement) {
            let stack = side.horizontal ? AnyLayout(HStackLayout(spacing:12)) : AnyLayout(VStackLayout(spacing:6))
            stack {
                if side.sign < 0 { slot(side) } else { localCard }
                Image(systemName:side.horizontal ? "arrow.left.arrow.right" : "arrow.up.arrow.down")
                    .foregroundStyle(.secondary).accessibilityLabel("相邻边缘")
                if side.sign < 0 { localCard } else { slot(side) }
            }
        } else {
            editor
        }
    }

    private var editor: some View {
        VStack(spacing: 6) {
            if discovering {
                ForEach(nearby.indices, id: \.self) { index in
                    let item = nearby[index]
                    HStack {
                        Label(item.Name, systemImage:"desktopcomputer").lineLimit(1)
                        Text(item.Address).foregroundStyle(.secondary)
                        Spacer()
                        Button("仅配对") { pairOnly?(item) }
                    }.padding(8).background(.primary.opacity(0.06), in:RoundedRectangle(cornerRadius:9))
                        .draggable(token + String(index))
                }
            } else if placement.isEmpty {
                Label(remote, systemImage:"desktopcomputer").lineLimit(1).fontWeight(.medium)
                    .padding(.horizontal,16).padding(.vertical,7)
                    .background(.blue.opacity(0.14), in:Capsule()).draggable(token)
            }
            Grid(horizontalSpacing:6,verticalSpacing:5) {
                GridRow { space; slot(.top); space }
                GridRow {
                    slot(.left)
                    localCard
                    slot(.right)
                }
                GridRow { space; slot(.bottom); space }
            }
        }
    }
    private var space: some View { Color.clear.gridCellUnsizedAxes([.horizontal,.vertical]) }

    static func drop(_ items:[String], token:String, nearby:[Candidate], side:ScreenEdge,
                     place:(ScreenEdge,Candidate?) -> Void) -> Bool {
        guard items.count == 1 else { return false }
        if nearby.isEmpty {
            guard items[0] == token else { return false }
            place(side,nil)
        } else {
            guard let index = nearby.indices.first(where: { token + String($0) == items[0] }) else { return false }
            place(side,nearby[index])
        }
        return true
    }

    @ViewBuilder private func slot(_ side: ScreenEdge) -> some View {
        let selected = side.rawValue == placement
        let highlight = drag.target == side
        let shape = RoundedRectangle(cornerRadius:9)
        let card = VStack(spacing:2) {
            if selected {
                Label(remote, systemImage:"desktopcomputer").fontWeight(.semibold).lineLimit(1)
                Text("在本机" + side.title + "侧").font(.caption)
            } else {
                Text(side.title + "侧").foregroundStyle(.secondary)
            }
        }.frame(maxWidth:.infinity).frame(height:48)
            .background(.blue.opacity(highlight ? 0.28 : selected ? 0.14 : 0.025),in:shape)
            .overlay(shape.stroke(selected || highlight ? Color.accentColor : .secondary.opacity(0.45),
                style: StrokeStyle(lineWidth:highlight ? 2 : 1,dash:selected || highlight ? [] : [4,4])))
            .contentShape(shape)
        if locked {
            card
        } else if selected {
            card.draggable(token).help("拖动 " + remote + " 调整位置")
        } else {
            Group {
                if nearby.count > 1 {
                    Menu {
                        ForEach(nearby,id:\.Address) { item in
                            Button(item.Name + " · " + item.Address) { place(side,item) }
                        }
                    } label: { card }.menuStyle(.borderlessButton)
                } else {
                    Button { place(side,nearby.first) } label: { card }.buttonStyle(.plain)
                }
            }
            .accessibilityLabel("放在本机" + side.title + "侧")
            .dropDestination(for:String.self) { items,_ in
                Self.drop(items,token:token,nearby:nearby,side:side,place:place)
            } isTargeted: { active in
                if active { drag.target = side } else if drag.target == side { drag.target = nil }
            }
        }
    }
}

struct PairConfirmation: View {
    let d: StateData
    let confirm: (String,String,Bool) -> Void
    private final class Model:ObservableObject {
        @Published var keyboard="yes"
        @Published var text=false
    }
    @StateObject private var model=Model()
    private final class Draft: ObservableObject { @Published var side: String? }
    @StateObject private var draft = Draft()
    var body: some View {
        let placement = draft.side ?? d.PairPlacement
        VStack(spacing:12) {
            Text(d.Pending).font(.headline)
            Text(d.Code).font(.system(size:32, weight:.medium, design:.monospaced)).tracking(4)
            if !placement.isEmpty {
                DeviceLayout(local:d.Name,remote:String(d.Pending.split(separator:"·").first ?? "另一台电脑"),
                             placement:placement,locked:d.Confirmed) { side,_ in draft.side = side.rawValue }
            }
            if d.Confirmed {
                Text("已确认，等待另一台电脑确认").foregroundStyle(.secondary)
            } else {
                Toggle("键鼠共享",isOn:Binding(get:{model.keyboard=="trustBoth"},set:{model.keyboard=$0 ? "trustBoth":"yes"}))
                Text("两台电脑都能发起跨屏控制，选择会保存在本机。").font(.caption).foregroundStyle(.secondary)
                Toggle("持续双向同步新复制的文本",isOn:$model.text)
                Button("两端一致，确认配对") { confirm(placement,model.keyboard,model.text) }
                    .buttonStyle(.borderedProminent).controlSize(.large)
                Text("两端勾选相同项目即可长期使用，也可以只配对。").font(.caption).foregroundStyle(.secondary)
            }
        }.frame(maxWidth:.infinity).padding(16).background(.blue.opacity(0.07),in:RoundedRectangle(cornerRadius:16))
    }
}
