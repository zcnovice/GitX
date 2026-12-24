import AppKit
import SwiftUI
import Testing
@testable import GitX

@MainActor
struct GlassMenuTests {
    @Test func shortMenusFitContentsAndLongBranchListsStopAtTheScrollLimit() {
        for scheme in [ColorScheme.light, .dark] {
            for language in AppLanguage.allCases {
                let width: CGFloat = language.isEnglish ? 304 : 256
                func size(_ count: Int) -> CGSize {
                    let list = GlassMenuList(width: width, maxHeight: 420, dismiss: {}) {
                        GlassMenuSection(language.t("本地分支", "Local Branches")) {
                            ForEach(0..<count, id: \.self) { index in
                                Button("feature/branch-\(index)", systemImage: "arrow.triangle.branch") {}
                                    .disabled(index == 0)
                            }
                        }
                        Divider()
                        Button(language.t("删除分支", "Delete Branch"), systemImage: "trash", role: .destructive) {}
                    }
                    .environment(\.colorScheme, scheme)
                    .environment(\.appLanguage, language)
                    return NSHostingView(rootView: list).fittingSize
                }

                let short = size(2)
                #expect(short.width == width)
                #expect(short.height > 100 && short.height < 180)
                #expect(size(100) == CGSize(width: width, height: 420))
            }
        }
    }

    @Test func longLabelsStayWithinTheMenuEvenWithIconsAndSubmenus() {
        let name = String(repeating: "feature/long-branch-name-", count: 10)
        let list = GlassMenuList(width: 256, dismiss: {}) {
            Button(name, systemImage: "pin") {}.glassMenuSelected(true)
            GlassSubmenu("Compare with \(name)") { Button(name) {} }
        }
        let size = NSHostingView(rootView: list).fittingSize
        #expect(size.width == 256)
        #expect(size.height < 140)
    }

    @Test func selectedMenuItemKeepsCompactRowHeight() {
        func size(selected: Bool) -> CGSize {
            let list = GlassMenuList(width: 256, dismiss: {}) {
                Button("main", systemImage: "arrow.triangle.branch") {}
                    .glassMenuSelected(selected)
            }
            return NSHostingView(rootView: list).fittingSize
        }
        #expect(size(selected: true) == size(selected: false))
    }

    @Test func fieldAndFloatingSurfacesPreserveControlSize() {
        for scheme in [ColorScheme.light, .dark] {
            let control = Color.clear.frame(width: 180, height: 34)
            let size = CGSize(width: 180, height: 34)
            let field = control.glassFieldSurface(cornerRadius: 8).environment(\.colorScheme, scheme)
            let floating = control.glassFloatingSurface(in: Capsule()).environment(\.colorScheme, scheme)
            #expect(NSHostingView(rootView: field).fittingSize == size)
            #expect(NSHostingView(rootView: floating).fittingSize == size)
        }
    }
}
