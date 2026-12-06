"use strict";

const editorTools = (() =>
{
  const exampleAss = "[V4+ Styles]\nFormat: Name, Fontname, Fontsize, PrimaryColour, OutlineColour, Bold, Italic, Outline, Alignment, MarginV\n" +
    "Style: 暖金强调,Noto Sans SC,65,&H008CE0FF,&H00190E10,-1,0,5,2,96\n" +
    "Style: 青蓝旁白,PingFang SC,48,&H00E5D59C,&H00231610,0,0,3,8,90";
  const styles = new Map();
  const effects = new Map();
  let stylePage = "current";
  let effectPage = "editor";
  let effectId;
  let preparedStyles = [];
  let lastRichCue;
  let exportPage = "subtitle";
  let hold;
  let suppressCardClickUntil = 0;
  const richSelection = { start: 0, end: 0 };

  function button(text, data, className = "soft-button")
  {
    const element = document.createElement("button");
    element.type = "button";
    element.className = className;
    Object.assign(element.dataset, data);
    element.textContent = text;
    return element;
  }

  function readPersonal()
  {
    try
    {
      return JSON.parse(localStorage.getItem("aeginext-web-libraries") || "{}");
    }
    catch
    {
      return {};
    }
  }

  function savePersonal()
  {
    try
    {
      localStorage.setItem("aeginext-web-libraries", JSON.stringify({
        styles: [...styles].filter(([, style]) => style.personal),
        effects: [...effects].filter(([, effect]) => effect.personal)
      }));
    }
    catch
    {
      // The active session still has its library.
    }
  }

  function showToolPage(kind, page)
  {
    if (kind === "style")
    {
      stylePage = page;
    }
    else
    {
      effectPage = page;
    }
    for (const tab of document.querySelectorAll("[data-" + kind + "-page]"))
    {
      const name = tab.getAttribute("data-" + kind + "-page");
      tab.setAttribute("aria-pressed", String(name === page));
      byId(kind + "-" + name).hidden = name !== page;
    }
  }

  function labelCue(cue)
  {
    const evidence = state.project.tracks[state.track].indexOf(cue) + 1;
    return sample.tracks[state.track].name + " · 第 " + evidence + " 条 · " + timeCode(cue.start);
  }

  function styleControls(cue)
  {
    byId("style-context").textContent = cue ? labelCue(cue) + " · " + cue.appearance.style : "先在时间线选择字幕";
    const form = byId("style-controls");
    for (const input of form.querySelectorAll("[data-style-key]"))
    {
      input.disabled = !cue;
      if (!cue)
      {
        continue;
      }
      const value = cue.appearance[input.dataset.styleKey];
      if (input.dataset.styleKey === "font" && ![...input.options].some(option => option.value === value))
      {
        input.add(new Option(value, value));
      }
      input.value = String(value);
    }
  }

  function libraryCard(title, description, body, kind, hasMenu)
  {
    const card = button("", { libraryKind: kind, libraryKey: title, libraryMenu: String(hasMenu) }, "library-card");
    card.setAttribute("aria-label", title);
    card.setAttribute("aria-pressed", "false");
    card.title = hasMenu ? "点击选用，长按或右键管理" : "点击选用";
    card.append(body, makeText("library-title", title), makeText("library-detail", description));
    return card;
  }

  function renderStyles()
  {
    byId("style-cards").replaceChildren(...[...styles].map(([name, style]) =>
    {
      const preview = makeText("style-preview", style.language === "ja" ? "可愛いですね" : "你好可爱啊");
      preview.style.color = style.color;
      preview.style.fontFamily = style.font;
      preview.style.fontWeight = style.bold ? "700" : "400";
      preview.style.fontStyle = style.italic ? "italic" : "normal";
      return libraryCard(name, style.font + " · " + style.size, preview, "style", style.personal);
    }));
    highlightLibrary();
  }

  function updateAppearance(cue, values, seek = true)
  {
    if (cue)
    {
      editProject(() => { Object.assign(cue.appearance, values); });
      if (seek && (state.time < cue.start || state.time >= cue.end))
      {
        stopPlayback();
        setTime(cue.start + .08, true);
      }
    }
  }

  function selectRichRange(start, end)
  {
    const textarea = byId("rich-text");
    richSelection.start = start;
    richSelection.end = end;
    textarea.focus({ preventScroll: true });
    textarea.setSelectionRange(start, end);
    renderRichInfo(selectedCue());
  }

  function renderRichInfo(cue)
  {
    const ranges = byId("rich-ranges");
    const selected = cue?.text.slice(richSelection.start, richSelection.end);
    byId("rich-context").textContent = selected ? "当前选区 · " + selected : "选中文字后设置局部外观。";
    ranges.replaceChildren(...(cue?.rich ?? []).map(range =>
    {
      const item = button(cue.text.slice(range.start, range.end), { tool: "select-rich", start: range.start, end: range.end });
      if (range.color)
      {
        item.style.color = range.color;
      }
      if (range.bold) item.classList.add("rich-bold");
      if (range.italic) item.classList.add("rich-italic");
      if (range.underline) item.classList.add("rich-underline");
      return item;
    }));
  }

  function richControls(cue)
  {
    const textarea = byId("rich-text");
    if (lastRichCue !== cue?.id)
    {
      lastRichCue = cue?.id;
      richSelection.start = richSelection.end = 0;
    }
    if (textarea.value !== (cue?.text ?? ""))
    {
      textarea.value = cue?.text ?? "";
    }
    textarea.disabled = !cue;
    renderRichInfo(cue);
  }

  function markRich(cue, properties)
  {
    const { start, end } = richSelection;
    if (!cue || end <= start)
    {
      notify("请先选择要调整的文字");
      return;
    }
    const cutPoints = [...new Set([0, start, end, cue.text.length, ...cue.rich.flatMap(range => [range.start, range.end])])].sort((a, b) => a - b);
    const next = [];
    for (let i = 0; i + 1 < cutPoints.length; i++)
    {
      const left = cutPoints[i];
      const right = cutPoints[i + 1];
      const previous = cue.rich.find(span => span.start <= left && span.end >= right);
      const { start: oldStart, end: oldEnd, ...existing } = previous ?? {};
      const withinSelection = left >= start && right <= end;
      const attrs = withinSelection ? properties === null ? {} : { ...existing, ...properties } : existing;
      if (Object.keys(attrs).length)
      {
        next.push({ start: left, end: right, ...attrs });
      }
    }
    editProject(() => { cue.rich = next; });
    if (state.time < cue.start || state.time >= cue.end)
    {
      setTime(cue.start + .08, true);
    }
  }

  function replaceText(cue, text)
  {
    const old = cue.text;
    let prefix = 0;
    let suffix = 0;
    while (prefix < old.length && prefix < text.length && old[prefix] === text[prefix])
    {
      prefix++;
    }
    while (suffix < old.length - prefix && suffix < text.length - prefix &&
      old[old.length - 1 - suffix] === text[text.length - 1 - suffix])
    {
      suffix++;
    }
    const delta = text.length - old.length;
    cue.rich = cue.rich.flatMap(range =>
    {
      const pieces = [];
      if (range.start < prefix)
      {
        pieces.push({ ...range, end: Math.min(range.end, prefix) });
      }
      if (range.end > old.length - suffix)
      {
        pieces.push({ ...range, start: Math.max(range.start, old.length - suffix) + delta, end: range.end + delta });
      }
      return pieces;
    });
    cue.text = text;
  }

  function decimal(value, fallback)
  {
    const number = Number(value);
    return value !== undefined && value !== "" && Number.isFinite(number) ? number : fallback;
  }

  function assColor(value, fallback)
  {
    const hex = value?.replace(/^&H/i, "").replace(/&$/, "").padStart(6, "0").slice(-6);
    return hex && /^[\da-f]{6}$/i.test(hex) ? "#" + hex.match(/../g).reverse().join("").toLowerCase() : fallback;
  }

  function readAssStyles(source)
  {
    let inStyles = false;
    let columns = [];
    const result = [];
    for (const line of source.split(/\r?\n/))
    {
      const text = line.trim();
      if (text.startsWith("["))
      {
        inStyles = /^\[V4\+? Styles\]$/i.test(text);
        columns = [];
      }
      if (inStyles && /^Format:/i.test(text))
      {
        columns = text.slice(7).split(",").map(item => item.trim().toLowerCase());
      }
      if (inStyles && columns.length && /^Style:/i.test(text))
      {
        const values = text.slice(6).split(",").map(item => item.trim());
        const fields = Object.fromEntries(columns.map((key, index) => [key, values[index]]));
        if (!fields.name || !fields.fontname)
        {
          continue;
        }
        const alignment = decimal(fields.alignment, 2);
        const size = clamp(decimal(fields.fontsize, 52), 18, 130);
        result.push({
          style: fields.name, font: fields.fontname, size, scale: size / 52,
          color: assColor(fields.primarycolour, "#ffffff"), outline: clamp(decimal(fields.outline, 3), 0, 12),
          outlineColor: assColor(fields.outlinecolour, "#14121a"), bold: decimal(fields.bold, 0) !== 0,
          italic: decimal(fields.italic, 0) !== 0, tracking: 0, margin: clamp(decimal(fields.marginv, 90) / sample.height, .01, .4),
          position: alignment >= 7 ? "top" : alignment >= 4 ? "center" : "bottom", language: state.track, personal: true
        });
      }
    }
    return result;
  }

  function previewImport(source)
  {
    preparedStyles = readAssStyles(source);
    const preview = byId("style-import-preview");
    preview.hidden = !preparedStyles.length;
    preview.replaceChildren(...preparedStyles.map(style =>
    {
      const entry = makeText("import-item", style.style + " · " + style.font + " · " + style.size);
      entry.style.color = style.color;
      return entry;
    }));
    const status = byId("style-import-status");
    status.hidden = Boolean(preparedStyles.length);
    status.textContent = "未找到 ASS 样式，请检查文件的 [V4+ Styles] 区段。";
    byId("style-import-confirm").disabled = !preparedStyles.length;
  }

  function resetImport()
  {
    preparedStyles = [];
    byId("style-import-file").value = "";
    byId("style-import-preview").hidden = true;
    byId("style-import-status").hidden = true;
    byId("style-import-confirm").disabled = true;
  }

  function uniqueName(name, library)
  {
    let result = name;
    let copy = 2;
    while (library.has(result))
    {
      result = name + " " + copy++;
    }
    return result;
  }

  function effectType(kind)
  {
    return ({
      "fade-in": "淡入", "fade-out": "淡出", "slide-in": "滑入",
      "pop-in": "缩放弹入", "letter-bounce": "逐字跳动"
    })[kind] ?? kind;
  }

  function selectedEffect(cue)
  {
    return cue?.effects.find(effect => effect.id === effectId) ?? cue?.effects[0];
  }

  function effectField(label, field, value, minimum, maximum, step, kind = "")
  {
    const element = document.createElement("label");
    element.textContent = label;
    const input = document.createElement("input");
    input.type = kind || "number";
    input.dataset.effectField = field;
    if (input.type === "checkbox")
    {
      input.checked = value;
    }
    else
    {
      input.min = minimum;
      input.max = maximum;
      input.step = step;
      input.value = Number(value.toFixed(3));
    }
    element.append(input);
    return element;
  }

  function renderEffectEditor(cue)
  {
    byId("effect-context").textContent = cue ? labelCue(cue) : "先在时间线选择字幕";
    const list = byId("effect-instances");
    const controls = byId("effect-controls");
    const effect = selectedEffect(cue);
    if (!effect)
    {
      list.replaceChildren();
      const message = makeText("effect-empty", "当前片段没有特效。");
      controls.replaceChildren(message, button("打开特效库", { tool: "show-effect-library" }));
      return;
    }
    effectId = effect.id;
    list.replaceChildren(...cue.effects.map(instance =>
    {
      const element = button(instance.name, { tool: "select-effect", effectId: instance.id });
      element.setAttribute("aria-pressed", String(instance.id === effectId));
      return element;
    }));
    const editor = document.createElement("div");
    editor.className = "attribute-list effect-fields";
    const span = Math.max(.04, cue.end - cue.start);
    editor.append(
      effectField("启用", "enabled", effect.enabled, 0, 1, 1, "checkbox"),
      effectField("开始（秒）", "start", effect.start, 0, span, .01),
      effectField("结束（秒）", "end", effect.end, .01, span, .01)
    );
    const parameters = { duration: ["持续（秒）", .04, 3, .01], scale: ["初始缩放", .05, 2, .01],
      distance: ["位移（像素）", -200, 200, 1], height: ["弹跳高度", 0, 200, 1], stagger: ["间隔（秒）", 0, 1, .01] };
    for (const [name, data] of Object.entries(parameters))
    {
      const value = effect.params[name];
      if (typeof value === "number")
      {
        editor.append(effectField(data[0], "param." + name, value, ...data.slice(1)));
      }
    }
    const row = document.createElement("div");
    row.className = "tool-actions";
    row.append(button("预览效果", { tool: "play-effect" }), button("查看脚本", { tool: "edit-effect-source" }),
      button("移除", { tool: "remove-effect" }, "plain-button"));
    controls.replaceChildren(editor, row);
  }

  function renderEffects()
  {
    const symbols = { "fade-in": "◐", "fade-out": "◑", "slide-in": "↥", "pop-in": "◈", "letter-bounce": "Aa" };
    byId("effect-cards").replaceChildren(...[...effects].map(([name, effect]) =>
    {
      const preview = makeText("effect-preview", symbols[effect.kind] ?? "✧");
      return libraryCard(name, effectType(effect.kind), preview, "effect", true);
    }));
    highlightLibrary();
  }

  function highlightLibrary()
  {
    const cue = selectedCue();
    const currentEffect = selectedEffect(cue);
    for (const card of document.querySelectorAll("[data-library-key]"))
    {
      const isStyle = card.dataset.libraryKind === "style";
      const activeName = isStyle ? cue?.appearance.style : currentEffect?.name;
      card.disabled = !cue;
      card.setAttribute("aria-pressed", String(activeName === card.dataset.libraryKey));
    }
  }

  function chooseCard(card)
  {
    const cue = selectedCue();
    if (!cue)
    {
      return;
    }
    const name = card.dataset.libraryKey;
    if (card.dataset.libraryKind === "style")
    {
      const style = styles.get(name);
      const keys = ["style", "font", "size", "color", "outline", "outlineColor", "bold", "italic", "tracking", "margin", "position"];
      if (keys.some(key => cue.appearance[key] !== style[key]))
      {
        updateAppearance(cue, structuredClone(style));
      }
      return;
    }
    const existing = cue.effects.find(instance => instance.name === name);
    if (existing)
    {
      effectId = existing.id;
      renderEffectEditor(cue);
      highlightLibrary();
    }
    else
    {
      addEffect(cue, name);
    }
  }

  function openCardMenu(card)
  {
    if (card.dataset.libraryMenu !== "true" || byId("library-menu-dialog").open)
    {
      return;
    }
    const name = card.dataset.libraryKey;
    const action = card.dataset.libraryKind === "style"
      ? button("移除个人样式", { tool: "remove-style", styleName: name })
      : button("查看脚本", { tool: "effect-source", effectName: name });
    byId("library-menu-title").textContent = name;
    byId("library-menu-actions").replaceChildren(action);
    showDialog("library-menu");
  }

  function cancelHold()
  {
    clearTimeout(hold?.timer);
    hold = undefined;
  }

  function configureCardMenus()
  {
    document.addEventListener("contextmenu", event =>
    {
      const card = event.target.closest('[data-library-menu="true"]');
      if (card)
      {
        event.preventDefault();
        cancelHold();
        openCardMenu(card);
      }
    });
    document.addEventListener("keydown", event =>
    {
      const card = event.target.closest('[data-library-menu="true"]');
      if (card && ((event.shiftKey && event.key === "F10") || event.key === "ContextMenu"))
      {
        event.preventDefault();
        openCardMenu(card);
      }
    });
    document.addEventListener("pointerdown", event =>
    {
      const card = event.target.closest('[data-library-menu="true"]');
      if (event.pointerType === "touch" && card)
      {
        cancelHold();
        hold = {
          x: event.clientX, y: event.clientY,
          timer: setTimeout(() =>
          {
            suppressCardClickUntil = performance.now() + 650;
            openCardMenu(card);
          }, 450)
        };
      }
    });
    document.addEventListener("pointermove", event =>
    {
      if (hold && Math.hypot(event.clientX - hold.x, event.clientY - hold.y) > 10)
      {
        cancelHold();
      }
    });
    document.addEventListener("pointercancel", cancelHold);
    document.addEventListener("pointerup", cancelHold);
  }

  function addEffect(cue, name)
  {
    if (!cue)
    {
      return;
    }
    const template = effects.get(name);
    const instance = { ...structuredClone(template), id: crypto.randomUUID(), start: 0, end: cue.end - cue.start, enabled: true };
    effectId = instance.id;
    editProject(() => { cue.effects.push(instance); });
  }

  function openScript(effect)
  {
    byId("script-name").value = effect?.name ?? "自定义淡入";
    byId("script-source").value = effect?.source ?? 'effect "fade-in" version 3\nvar duration = 300ms\n';
    byId("script-status").hidden = true;
    showDialog("effect-script");
  }

  function validateScript()
  {
    const source = byId("script-source").value;
    const match = source.match(/^\s*effect\s+"(fade-in|fade-out|slide-in|pop-in|letter-bounce)"\s+version\s+3\s*$/m);
    const status = byId("script-status");
    status.hidden = false;
    if (!match)
    {
      status.textContent = "需声明支持的 version 3 模板，例如 effect \"fade-in\" version 3。";
      return null;
    }
    const kind = match[1];
    const existing = [...effects.values()].find(effect => effect.kind === kind);
    const params = { duration: .3, ...existing?.params };
    for (const key of ["duration", "distance", "height", "stagger", "scale"])
    {
      const declaration = source.match(new RegExp("^\\s*var\\s+" + key + "\\s*=\\s*(?:vec2\\()?(-?\\d+(?:\\.\\d+)?)(ms|s)?", "m"));
      if (declaration)
      {
        params[key] = Number(declaration[1]) / (declaration[2] === "ms" ? 1000 : 1);
      }
    }
    if (params.duration <= 0 || params.duration > 10)
    {
      status.textContent = "持续时间需在 0 到 10 秒内。";
      return null;
    }
    status.textContent = "可预览 " + effectType(kind) + " · 持续 " + params.duration + " 秒";
    return { kind, source, params, personal: true };
  }

  function renderCaption(element, cue, text)
  {
    if (!cue)
    {
      element.hidden = true;
      return;
    }
    element.hidden = false;
    const style = cue.appearance;
    element.style.fontFamily = '"' + style.font.replaceAll('"', "") + '", sans-serif';
    element.style.fontWeight = style.bold ? "700" : "500";
    element.style.fontStyle = style.italic ? "italic" : "normal";
    element.style.color = style.color;
    element.style.letterSpacing = (style.tracking ?? 0) / 16 + "px";
    element.style.setProperty("--cue-size", style.size * 100 / sample.width + "cqw");
    element.style.setProperty("--outline", style.outline * 100 / sample.width + "cqw");
    element.style.setProperty("--outline-color", style.outlineColor);
    element.style.setProperty("--cue-margin", (style.margin * 100) + "%");
    element.dataset.position = style.position;
    const relativeTime = state.time - cue.start;
    const active = cue.effects.filter(effect => effect.enabled && relativeTime >= effect.start && relativeTime < effect.end);
    const letter = active.find(effect => effect.kind === "letter-bounce");
    const renderKey = JSON.stringify([cue.id, text, cue.rich, Boolean(letter)]);
    if (element.dataset.renderKey !== renderKey)
    {
      element.dataset.renderKey = renderKey;
      element.replaceChildren();
      const groups = new Intl.Segmenter(undefined, { granularity: "grapheme" }).segment(text);
      for (const group of groups)
      {
        const range = cue.rich.find(item => group.index >= item.start && group.index < item.end);
        if (range || letter)
        {
          const span = document.createElement("span");
          span.textContent = group.segment;
          if (range?.bold) span.style.fontWeight = "800";
          if (range?.italic) span.style.fontStyle = "italic";
          if (range?.underline) span.style.textDecoration = "underline";
          if (range?.color) span.style.color = range.color;
          if (letter) span.classList.add("bouncing-letter");
          element.append(span);
        }
        else
        {
          element.append(document.createTextNode(group.segment));
        }
      }
    }

    let opacity = 1;
    let scale = 1;
    let offset = 0;
    for (const effect of active)
    {
      const elapsed = relativeTime - effect.start;
      const length = Math.max(.01, Math.min(effect.params.duration ?? .3, effect.end - effect.start));
      const progress = clamp(elapsed / length, 0, 1);
      if (effect.kind === "fade-in") opacity *= progress;
      if (effect.kind === "fade-out") opacity *= clamp((effect.end - relativeTime) / length, 0, 1);
      if (effect.kind === "slide-in") offset += (effect.params.distance ?? 26) * (1 - progress) / 4;
      if (effect.kind === "pop-in") scale *= (effect.params.scale ?? .75) + (1 - (effect.params.scale ?? .75)) * (1 - Math.pow(1 - progress, 3));
    }
    element.style.opacity = opacity;
    element.style.transform = "translateY(" + offset + "px) scale(" + scale + ")";
    if (letter)
    {
      const elapsed = relativeTime - letter.start;
      const duration = Math.max(.04, letter.params.duration ?? .3);
      [...element.children].forEach((child, index) =>
      {
        const progress = clamp((elapsed - index * (letter.params.stagger ?? .03)) / duration, 0, 1);
        child.style.transform = "translateY(" + (-Math.sin(Math.PI * progress) * (letter.params.height ?? 18) / 4) + "px)";
      });
    }
  }

  function showExport(page)
  {
    exportPage = page;
    byId("subtitle-export-page").hidden = page !== "subtitle";
    byId("encode-export-page").hidden = page !== "encode";
    for (const tab of document.querySelectorAll("[data-export-page]"))
    {
      tab.setAttribute("aria-pressed", String(tab.dataset.exportPage === page));
    }
    byId("encode-status").hidden = true;
    encodeFilename();
  }

  function encodeFilename()
  {
    const format = byId("export-form").elements.container.value;
    byId("encode-filename").textContent = sample.title + "-双语." + format.toLowerCase();
  }

  function render()
  {
    const cue = selectedCue();
    styleControls(cue);
    richControls(cue);
    renderEffectEditor(cue);
    highlightLibrary();
  }

  const tools = {
    "save-style": cue =>
    {
      if (!cue) return;
      byId("style-save-name").value = cue.appearance.style + " 副本";
      showDialog("style-save");
    },
    "demo-style": cue => updateAppearance(cue, { size: 70, scale: 70 / 52, color: "#ffe08a", bold: true, outline: 5 }),
    "reset-style": cue =>
    {
      const original = sample.tracks[state.track].cues.find(line => line.id === cue?.id);
      if (original) updateAppearance(cue, structuredClone(original.appearance));
    },
    "remove-style": (_, data) =>
    {
      styles.delete(data.styleName);
      savePersonal();
      byId("library-menu-dialog").close();
      renderStyles();
    },
    "open-style-import": () => { resetImport(); showDialog("style-import"); },
    "demo-import": () => previewImport(exampleAss),
    "confirm-import": () =>
    {
      for (const style of preparedStyles)
      {
        const name = uniqueName(style.style, styles);
        styles.set(name, { ...style, style: name });
      }
      savePersonal();
      renderStyles();
      byId("style-import-dialog").close();
      notify("已导入 " + preparedStyles.length + " 个样式");
    },
    "demo-rich": cue =>
    {
      if (!cue?.text) return;
      const start = cue.text.startsWith("「") ? 1 : 0;
      selectRichRange(start, Math.min(cue.text.length, start + 4));
      markRich(cue, { color: "#ffe08a", bold: true, underline: true });
    },
    "select-rich": (_, data) => selectRichRange(Number(data.start), Number(data.end)),
    "show-effect-library": () => showToolPage("effect", "library"),
    "demo-effect": () =>
    {
      const example = state.project.tracks[state.track].find(item => item.effects.length);
      if (example)
      {
        selectCue(state.track, example.id);
        setTime(example.start + .25, true);
      }
    },
    "select-effect": (cue, data) => { effectId = data.effectId; renderEffectEditor(cue); },
    "effect-source": (_, data) =>
    {
      byId("library-menu-dialog").close();
      openScript(effects.get(data.effectName));
    },
    "edit-effect-source": cue => openScript(selectedEffect(cue)),
    "new-effect": () => openScript(),
    "validate-script": validateScript,
    "remove-effect": cue =>
    {
      const effect = selectedEffect(cue);
      if (effect) editProject(() => { cue.effects = cue.effects.filter(instance => instance.id !== effect.id); });
    },
    "play-effect": cue =>
    {
      if (!cue) return;
      stopPlayback();
      setTime(cue.start + (selectedEffect(cue)?.start ?? 0), true);
      togglePlayback();
    },
    "open-encode": () => { showDialog("export"); showExport("encode"); },
    "simulate-encode": () =>
    {
      const form = byId("export-form");
      const status = byId("encode-status");
      status.hidden = false;
      status.textContent = "压制配置已就绪 · " + form.elements.codec.value + " · " +
        form.elements.resolution.value + " · " + form.elements.burn.value + "。示例未生成视频文件。";
    }
  };

  function initialize()
  {
    for (const [track, data] of Object.entries(sample.tracks))
    {
      for (const cue of data.cues)
      {
        if (!styles.has(cue.appearance.style))
        {
          styles.set(cue.appearance.style, { ...cue.appearance, language: track });
        }
        for (const effect of cue.effects)
        {
          effects.set(effect.name, effect);
        }
      }
    }
    const personal = readPersonal();
    for (const [name, style] of personal.styles ?? []) styles.set(name, style);
    for (const [name, effect] of personal.effects ?? []) effects.set(name, effect);

    renderStyles();
    renderEffects();
    configureCardMenus();
    document.addEventListener("click", event =>
    {
      const control = event.target.closest("button");
      if (!control) return;
      const data = control.dataset;
      const cue = selectedCue();
      if (data.tool)
      {
        tools[data.tool]?.(cue, data);
      }
      if (data.libraryKey && performance.now() > suppressCardClickUntil)
      {
        chooseCard(control);
      }
      if (data.stylePage) showToolPage("style", data.stylePage);
      if (data.effectPage) showToolPage("effect", data.effectPage);
      if (data.exportPage) showExport(data.exportPage);
      if (data.rich) markRich(cue, data.rich === "clear" ? null : { [data.rich]: true });
    });

    byId("style-controls").addEventListener("change", event =>
    {
      const input = event.target;
      const key = input.dataset.styleKey;
      if (!key) return;
      const value = key === "bold" ? input.value === "true" : input.type === "number" ?
        clamp(decimal(input.value, 52), Number(input.min), Number(input.max)) : input.value;
      updateAppearance(selectedCue(), key === "size" ? { size: value, scale: value / 52 } : { [key]: value });
    });

    byId("style-import-file").addEventListener("change", async event =>
    {
      const file = event.target.files?.[0];
      if (!file) return;
      try
      {
        if (file.size > 4 * 1024 * 1024)
        {
          throw new Error("ASS 文件需小于 4 MB。");
        }
        previewImport(await file.text());
      }
      catch (error)
      {
        resetImport();
        const status = byId("style-import-status");
        status.hidden = false;
        status.textContent = error.message;
      }
    });

    byId("style-save-form").addEventListener("submit", event =>
    {
      event.preventDefault();
      const cue = selectedCue();
      const value = byId("style-save-name").value.trim();
      if (!cue || !value) return;
      const name = uniqueName(value, styles);
      styles.set(name, { ...cue.appearance, style: name, language: state.track, personal: true });
      savePersonal();
      renderStyles();
      byId("style-save-dialog").close();
      showToolPage("style", "library");
    });

    const rich = byId("rich-text");
    const storeSelection = () =>
    {
      richSelection.start = rich.selectionStart;
      richSelection.end = rich.selectionEnd;
      renderRichInfo(selectedCue());
    };
    for (const name of ["select", "keyup", "pointerup"])
    {
      rich.addEventListener(name, storeSelection);
    }
    const applyText = () =>
    {
      const cue = selectedCue();
      if (cue && cue.text !== rich.value)
      {
        editProject(() => { replaceText(cue, rich.value); });
        storeSelection();
      }
    };
    rich.addEventListener("change", applyText);
    rich.addEventListener("blur", applyText);
    byId("rich-color").addEventListener("change", event => markRich(selectedCue(), { color: event.target.value }));

    byId("effect-controls").addEventListener("change", event =>
    {
      const input = event.target;
      const field = input.dataset.effectField;
      const cue = selectedCue();
      const effect = selectedEffect(cue);
      if (!field || !effect) return;
      if (field === "enabled")
      {
        editProject(() => { effect.enabled = input.checked; });
        return;
      }
      const value = clamp(decimal(input.value, 0), Number(input.min), Number(input.max));
      editProject(() =>
      {
        if (field === "start") effect.start = Math.min(value, effect.end - .01);
        else if (field === "end") effect.end = Math.max(value, effect.start + .01);
        else effect.params[field.slice("param.".length)] = value;
      });
    });

    byId("effect-script-form").addEventListener("submit", event =>
    {
      event.preventDefault();
      const definition = validateScript();
      const value = byId("script-name").value.trim();
      if (!definition || !value) return;
      const name = uniqueName(value, effects);
      effects.set(name, { ...definition, name });
      savePersonal();
      renderEffects();
      byId("effect-script-dialog").close();
      showToolPage("effect", "library");
    });

    byId("export-form").addEventListener("change", () =>
    {
      if (exportPage === "encode")
      {
        encodeFilename();
        byId("encode-status").hidden = true;
      }
    });
    showToolPage("style", stylePage);
    showToolPage("effect", effectPage);
  }

  return { initialize, render, renderCaption, replaceText, showExport };
})();
