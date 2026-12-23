"""Device-side workbench scenarios driven through adb and uiautomator."""

import json
import re
import struct
import subprocess
import time
import xml.etree.ElementTree as ET

PACKAGE = "com.yosymph.aeginext.mobile"
DUMP_PATH = "/data/local/tmp/aeginext-parity-ui.xml"


class WorkbenchDevice:
    def __init__(self, adb, serial, output, environment):
        self.adb = adb
        self.serial = serial
        self.output = output
        self.environment = environment

    def command(self, *args, timeout=30):
        return subprocess.check_output(
            [self.adb, "-s", self.serial, *args], timeout=timeout, env=self.environment,
        )

    def shell(self, *args, timeout=30):
        return self.command("shell", *args, timeout=timeout)

    def start(self):
        resolved = self.shell("cmd", "package", "resolve-activity", "--brief",
                              "-a", "android.intent.action.MAIN", "-c", "android.intent.category.LAUNCHER",
                              PACKAGE).decode().strip().splitlines()
        component = resolved[-1] if resolved else ""
        if not component.startswith(f"{PACKAGE}/"):
            raise RuntimeError(f"找不到 Android 应用启动入口 {component}")
        started = self.shell("am", "start", "-W", "-n", component).decode()
        if "Status: ok" not in started:
            raise RuntimeError(f"Android 应用未能启动\n{started.strip()}")

    def close(self):
        self.shell("am", "force-stop", PACKAGE)

    def display_scale(self):
        density = self.shell("wm", "density").decode()
        match = re.findall(r"(?:Physical|Override) density:\s*(\d+)", density)
        if not match or int(match[-1]) <= 0:
            raise RuntimeError("无法读取 Android 模拟器实际显示密度")
        return int(match[-1]) / 160

    def native_landscape(self):
        dimensions = self.shell("wm", "size").decode()
        match = re.search(r"Physical size:\s*(\d+)x(\d+)", dimensions)
        if match is None:
            raise RuntimeError("无法读取 Android 模拟器的物理屏幕尺寸")
        return int(match[1]) > int(match[2])

    def rotate(self, landscape):
        rotation = "1" if landscape != self.native_landscape() else "0"
        self.shell("wm", "fixed-to-user-rotation", "enabled")
        self.shell("wm", "user-rotation", "lock", rotation)
        deadline = time.monotonic() + 12
        while time.monotonic() < deadline:
            _, screen = self.screenshot()
            if (screen[2] > screen[3]) == landscape:
                return
            time.sleep(0.25)
        raise RuntimeError("Android 模拟器未切换到要求的屏幕方向")

    def resize(self, size):
        width, height = sorted(size, reverse=self.native_landscape())
        self.shell("wm", "size", f"{width}x{height}")

    def prepare_viewport(self, landscape, ios_viewport, pixels_per_unit):
        self.start()
        try:
            self.rotate(landscape)
            if ios_viewport is None:
                return
            target = [round(size * pixels_per_unit) for size in ios_viewport[2:]]
            for _ in range(3):
                _, _, usable_width, usable_height = self.wait_for(["workbench.screen"])["workbench.screen"]
                if target == [usable_width, usable_height]:
                    return
                _, screen = self.screenshot()
                self.resize((target[0] + screen[2] - usable_width, target[1] + screen[3] - usable_height))
                self.rotate(landscape)
        finally:
            self.close()

    def run(self, language, pixels_per_unit):
        self.output.mkdir()
        self.pixels_per_unit = pixels_per_unit
        try:
            self.start()
            self.assert_new_project_language(language)
            self.capture("welcome", ["welcome.new", "welcome.open"])
            self.tap("welcome.library")
            self.capture("library", ["library.close", "library.styles", "library.effects", "library.transfer"],
                         viewport_id="library.screen")
            self.tap("library.voices")
            self.assert_enabled("library.voice.create")
            self.capture("libraryvoices", ["library.close", "library.voices", "library.voice.create"],
                         viewport_id="library.screen")
            self.tap("library.videoPresets")
            self.assert_enabled("library.new.videoPreset")
            self.capture("libraryvideopresets", ["library.close", "library.videoPresets", "library.new.videoPreset"],
                         viewport_id="library.screen")
            self.tap("library.close")
            self.tap("welcome.new")
            self.wait_for(["workbench.preview"])
            compact = "phone.styles" in self.tree()
            panel_selector = "phone.styles" if compact else "dock.styles"
            anchors = [
                "workbench.project", "workbench.export", "workbench.preview",
                "workbench.timeline", "transport.play", "transport.loop",
                "phone.timeline" if compact else "workbench.layouts",
            ]
            self.capture("workbench", anchors)
            self.assert_checked("transport.loop", False)
            self.tap("transport.loop")
            self.assert_checked("transport.loop", True)
            self.tap("transport.loop")
            self.assert_checked("transport.loop", False)
            self.tap("phone.subtitles" if compact else "dock.subtitles")
            self.reveal_subtitle_toolbar_end()
            self.assert_checked("subtitles.show.duration", True)
            self.tap(panel_selector)
            self.capture("styles", ["workbench.preview", "styles.panel", panel_selector])
            self.check_library_import("styles")
            effects_selector = "phone.effects" if compact else "dock.effects"
            self.tap(effects_selector)
            self.capture("effects", ["workbench.preview", "effects.panel", effects_selector])
            self.check_library_import("effects")
            self.tap_project_action("workbench.library")
            self.capture_library_details()
            self.tap("workbench.export")
            self.capture("export", ["export.sheet", "export.close"])
            self.tap("export.close")
            self.tap_project_action("workbench.settings")
            self.capture("settings", ["settings.sheet", "settings.close"])
            self.tap("settings.appearance")
            self.capture("settingdetails", ["settings.sheet", "settings.appearance.language", "settings.timeline.drag.offset"], modal="settings")
            self.assert_checked("settings.timeline.drag.offset", True)
            self.tap("settings.timeline.drag.offset")
            self.assert_checked("settings.timeline.drag.offset", False)
            self.tap("settings.timeline.drag.offset")
            self.assert_checked("settings.timeline.drag.offset", True)
            self.tap("settings.back")
            self.reveal("settings.speech.analysis")
            self.tap("settings.speech.analysis")
            self.capture("speechsettings", ["settings.sheet", "speech.device.koumori"], modal="settings")
            self.tap("settings.back")
            self.tap("settings.close")
            if compact and self.window_viewport[2] > self.window_viewport[3]:
                self.tap("workbench.tasks.active")
            else:
                self.tap_project_action("workbench.tasks")
            self.capture("tasks", ["tasks.sheet", "tasks.close"])
        except (RuntimeError, subprocess.SubprocessError):
            self.capture_failure()
            raise
        finally:
            self.close()
            self.shell("rm", "-f", DUMP_PATH)

    def check_library_import(self, panel):
        self.tap(f"{panel}.library")
        self.tap(f"{panel}.import")
        self.wait_for(["library.import"])
        self.tap("library.close")

    def capture_library_details(self):
        self.tap("library.styles")
        self.tap("library.new.style")
        self.wait_for(["library.name", "library.style.format", "library.style.preview"])
        self.tap("library.name")
        # Landscape keyboards may open a full-screen editor above the save button.
        self.wait_for(["library.name"])
        if b"mInputShown=true" in self.shell("dumpsys", "input_method"):
            self.shell("input", "keyevent", "BACK")
            self.wait_for(["library.name", "library.save"])
        self.shell("input", "text", "Parity%sstyle")
        self.tap("library.save")

        self.tap("library.effects")
        self.tap("library.new.effect")
        self.capture("libraryeditor", ["library.back", "library.name", "library.source"],
                     viewport_id="library.editor")
        self.tap("library.back")

        self.reveal("library.builtin.fadein")
        self.tap("library.builtin.fadein")
        self.reveal("library.preview.frame", "library.preview.play", "library.preview.position")
        self.assert_enabled("library.preview.play")
        self.tap("library.preview.position")
        self.capture("librarypreview", ["library.back", "library.preview.frame", "library.preview.play"],
                     viewport_id="library.editor")
        self.tap("library.back")

        self.tap("library.transfer")
        self.tap("library.export")
        self.tap("library.export.all")
        self.assert_enabled("library.export.save")
        self.capture("libraryexport", ["library.back", "library.export.all", "library.export.save"],
                     viewport_id="library.export.selection")
        self.tap("library.back")
        self.tap("library.close")

    def document(self):
        # A transition can yield a null root with a zero exit code. Never reuse a previous screen.
        deadline = time.monotonic() + 24
        while True:
            self.shell("rm", "-f", DUMP_PATH)
            try:
                self.shell("uiautomator", "dump", DUMP_PATH, timeout=15)
                return ET.fromstring(self.command("exec-out", "cat", DUMP_PATH))
            except (ET.ParseError, subprocess.SubprocessError):
                if time.monotonic() >= deadline:
                    raise
                time.sleep(0.3)

    def reveal_subtitle_toolbar_end(self):
        for _ in range(4):
            if "subtitles.show.duration" in self.tree():
                return
            x, y, width, height = self.wait_for(["subtitles.toolbar"])["subtitles.toolbar"]
            middle_y = y + height // 2
            self.shell("input", "swipe", str(x + width * 9 // 10), str(middle_y),
                       str(x + width // 10), str(middle_y), "350")
        self.wait_for(["subtitles.show.duration"])

    def assert_checked(self, identifier, expected):
        resource_id = f"{PACKAGE}:id/{identifier.replace('.', '_')}"
        deadline = time.monotonic() + 12
        while time.monotonic() < deadline:
            node = self.document().find(f".//node[@resource-id='{resource_id}']")
            if node is not None and node.get("checkable") == "true" and (node.get("checked") == "true") == expected:
                return
            time.sleep(0.3)
        raise RuntimeError(f"Android 控件 {identifier} 的开关状态与预期不同")

    def assert_new_project_language(self, language):
        self.wait_for(["welcome.new"])
        welcome = self.document().find(f".//node[@resource-id='{PACKAGE}:id/welcome_new']")
        expected = {"en": "new project", "zh-Hans": "新建工程"}[language]
        labels = [] if welcome is None else [
            node.get(key, "").casefold() for node in welcome.iter("node") for key in ("text", "content-desc")
        ]
        if expected not in labels:
            raise RuntimeError(f"Android 未使用 {language} 语言显示欢迎页")

    def capture_failure(self):
        for filename, capture in (
            ("failure.png", lambda: self.screenshot()[0]),
            ("failure.xml", lambda: ET.tostring(self.document(), encoding="utf-8")),
            ("failure-crash.txt", lambda: self.shell("logcat", "-b", "crash", "-d")),
            ("failure-logcat.txt", lambda: self.shell("logcat", "-d", "-t", "1500")),
        ):
            try:
                (self.output / filename).write_bytes(capture())
            except (OSError, RuntimeError, subprocess.SubprocessError, ET.ParseError):
                continue

    def tree(self):
        document = self.document()
        prefix = f"{PACKAGE}:id/"
        nodes = {}
        for node in document.iter("node"):
            resource = node.get("resource-id", "")
            if resource.startswith(prefix):
                identifier = resource.removeprefix(prefix).replace("_", ".")
                bounds = [int(number) for number in re.findall(r"-?\d+", node.get("bounds", ""))]
                if len(bounds) == 4:
                    left, top, right, bottom = bounds
                    if left < right and top < bottom:
                        nodes.setdefault(identifier, (left, top, right - left, bottom - top))
        return nodes

    def wait_for(self, identifiers):
        deadline = time.monotonic() + 24
        errors = []
        nodes = {}
        while time.monotonic() < deadline:
            try:
                nodes = self.tree()
                if all(identifier in nodes for identifier in identifiers):
                    return nodes
            except (subprocess.SubprocessError, ET.ParseError) as error:
                errors.append(str(error))
            time.sleep(0.3)
        detail = errors[-1] if errors else ", ".join(sorted(nodes))
        raise RuntimeError(f"Android 界面缺少控件 {identifiers}，最后一次观察为 {detail}")

    def tap(self, identifier):
        left, top, width, height = self.wait_for([identifier])[identifier]
        self.shell("input", "tap", str(left + width // 2), str(top + height // 2))

    def reveal(self, *identifiers):
        for _ in range(8):
            nodes = self.tree()
            if all(identifier in nodes for identifier in identifiers):
                return
            _, (_, _, width, height) = self.screenshot()
            x = str(width * 85 // 100)
            self.shell("input", "swipe", x, str(height * 78 // 100), x, str(height * 46 // 100), "350")
        raise RuntimeError(f"滚动后未找到 {identifiers}")

    def assert_enabled(self, identifier):
        self.wait_for([identifier])
        resource = f"{PACKAGE}:id/{identifier.replace('.', '_')}"
        deadline = time.monotonic() + 8
        while time.monotonic() < deadline:
            node = self.document().find(f".//node[@resource-id='{resource}']")
            if node is not None and node.get("enabled") == "true":
                return
            time.sleep(0.3)
        raise RuntimeError(f"预期操作可用 {identifier}")

    def tap_project_action(self, identifier):
        self.tap("workbench.project")
        if identifier not in self.wait_for(["workbench.welcome"]):
            left, top, width, height = self.wait_for(["workbench.popup.menu"])["workbench.popup.menu"]
            x = str(left + width // 2)
            for _ in range(3):
                self.shell("input", "swipe", x, str(top + height * 4 // 5), x, str(top + height // 5), "350")
                if identifier in self.tree():
                    break
        self.tap(identifier)

    def capture(self, name, identifiers, modal=None, viewport_id=None):
        workbench = name in {"welcome", "workbench", "styles", "effects"}
        viewport_id = viewport_id or ("workbench.screen" if workbench else f"{modal or name}.sheet")
        nodes = self.wait_for([*identifiers, viewport_id])
        screenshot, screen = self.screenshot()
        viewport = nodes[viewport_id]
        if workbench:
            self.window_viewport = viewport
        (self.output / f"{name}.png").write_bytes(screenshot)
        data = {
            "screen": screen, "viewport": viewport, "windowViewport": self.window_viewport, "pixelsPerUnit": self.pixels_per_unit,
            "nodes": {key: nodes[key] for key in identifiers},
        }
        (self.output / f"{name}.json").write_text(json.dumps(data, sort_keys=True) + "\n", encoding="utf-8")

    def screenshot(self):
        screenshot = self.command("exec-out", "screencap", "-p")
        if not screenshot.startswith(b"\x89PNG\r\n\x1a\n"):
            raise RuntimeError("Android 屏幕截图无效")
        width, height = struct.unpack(">II", screenshot[16:24])
        return screenshot, [0, 0, width, height]
