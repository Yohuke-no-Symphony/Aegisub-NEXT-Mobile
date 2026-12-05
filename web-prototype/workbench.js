"use strict";

const sample = window.aegiSample;
const { duration, framesPerSecond } = sample;
const standardLayout = { width: 61, height: 62, swapped: false, inspector: true, tab: "subtitles" };
const builtInLayouts = {
  standard: standardLayout,
  timing: { ...standardLayout, width: 56, height: 47 },
  effects: { ...standardLayout, width: 50, height: 66, tab: "effects" }
};
const tracks = Object.fromEntries(Object.entries(sample.tracks).map(([track, data]) => [track, structuredClone(data.cues)]));
const zoomLevels = [.25, .5, .75, 1, 1.5, 2, 3];
const iconPaths = {
  tablet: "M3.5 3.5h17v17h-17z M10 17.3h4",
  phone: "M6.5 2.8h11v18.4h-11z M10.5 17.8h3",
  project: "M5 3.5h9l5 5v12H5z M14 3.5v5h5 M8 13h8 M8 16.5h5",
  undo: "M9 6 4 11l5 5 M4.5 11h10a4 4 0 0 1 4 4v2",
  redo: "M15 6l5 5-5 5 M19.5 11h-10a4 4 0 0 0-4 4v2",
  layout: "M3 4.5h18v15H3z M3 14h18 M13 4.5V14",
  export: "M12 15V3.5 M8 7.5l4-4 4 4 M4.5 12v7.5h15V12",
  monitor: "M3 4.5h18v13H3z M9 21h6 M12 17.5V21",
  expand: "M8.5 4H4v4.5 M15.5 4H20v4.5 M4 15.5V20h4.5 M20 15.5V20h-4.5",
  play: "M9 5.5 19 12 9 18.5Z",
  pause: "M9 6v12 M15 6v12",
  previous: "M6 6v12 M17.5 6 9 12l8.5 6z",
  next: "M18 6v12 M6.5 6l8.5 6-8.5 6z",
  subtitles: "M3 5.5h18v13H3z M6.5 11.5h4.5 M14 11.5h3.5 M6.5 15h10.5",
  styles: "M4 19 10 5l6 14 M6 14h8 M17 11h3 M18.5 11v8",
  effects: "M12 3.5 14 9l5.5 2-5.5 2L12 18.5 10 13l-5.5-2L10 9z M19.5 16.5v4 M17.5 18.5h4",
  slide: "M3.5 20h17 M12 16V4 M7 9l5-5 5 5",
  plus: "M12 5v14 M5 12h14",
  minus: "M5 12h14",
  trash: "M5 7h14 M9 7V4h6v3 M7 7l1 13h8l1-13 M10 10.5v6 M14 10.5v6",
  timeline: "M3 4.5h18v15H3z M3 9h18 M6 6.8h1 M10 6.8h1 M14 6.8h1 M6 13h5 M12 16h6",
  magnet: "M5 5v7a7 7 0 0 0 14 0V5h-4v7a3 3 0 0 1-6 0V5z M5 9h4 M15 9h4",
  wave: "M3 12h2l2-5 3 10 2-13 3 16 2-8h4",
  more: "M5 12h.1 M12 12h.1 M19 12h.1",
  close: "M6 6l12 12 M18 6 6 18",
  swap: "M3.5 8h16 M15.5 4l4 4-4 4 M20.5 16h-16 M8.5 12l-4 4 4 4",
  "zoom-out": "M15 15l5 5 M16.5 10a6.5 6.5 0 1 1-13 0 6.5 6.5 0 0 1 13 0 M7 10h6"
};
const iconCache = new Map();

function paintIcon(element)
{
  const symbol = element.dataset.icon;
  if (!iconCache.has(symbol))
  {
    const canvas = document.createElement("canvas");
    canvas.width = canvas.height = 72;
    const context = canvas.getContext("2d");
    context.scale(3, 3);
    context.strokeStyle = context.fillStyle = "#fff";
    context.lineWidth = symbol === "more" ? 3 : 1.65;
    context.lineJoin = context.lineCap = "round";
    const path = new Path2D(iconPaths[symbol]);
    if (symbol === "play")
    {
      context.fill(path);
    }
    context.stroke(path);
    iconCache.set(symbol, canvas.toDataURL("image/png"));
  }
  element.style.setProperty("--icon", 'url("' + iconCache.get(symbol) + '")');
  element.setAttribute("aria-hidden", "true");
}

function loadLayouts()
{
  try
  {
    return JSON.parse(localStorage.getItem("aeginext-web-layouts") || "{}");
  }
  catch
  {
    return {};
  }
}

const savedLayouts = loadLayouts();
const state = {
  project: { tracks },
  device: matchMedia("(max-width: 540px), (max-width: 760px) and (pointer: coarse)").matches ? "iphone" : "ipad",
  phoneTab: "timeline",
  layout: { ...standardLayout, ...savedLayouts.current },
  presets: Array.isArray(savedLayouts.presets) ? savedLayouts.presets : [],
  selections: Object.fromEntries(Object.entries(tracks).map(([key, cues]) => [key, cues.find(cue => cue.start <= sample.initialTime && cue.end > sample.initialTime)?.id ?? cues[0].id])),
  track: "zh",
  time: sample.initialTime,
  playing: false,
  zoom: 1,
  snap: true,
  past: [],
  future: []
};

const byId = id => document.getElementById(id);
const stage = byId("stage");
const video = byId("sample-video");
const workspace = byId("workspace");
const upperWorkspace = byId("upper-workspace");
const timeline = byId("timeline-content");
const timelineScroll = byId("timeline-scroll");
const cueList = byId("cue-list");
const cueText = byId("cue-text");
const cueStart = byId("cue-start");
const cueEnd = byId("cue-end");
const captions = [...document.querySelectorAll("[data-caption]")];
const timeDisplays = [...document.querySelectorAll("[data-time]")];
const clamp = (value, minimum, maximum) => Math.max(minimum, Math.min(maximum, value));
const line = (track, id) => state.project.tracks[track].find(cue => cue.id === id);
const selectedCue = () => line(state.track, state.selections[state.track]);

function rememberLayout()
{
  try
  {
    localStorage.setItem("aeginext-web-layouts", JSON.stringify({ current: state.layout, presets: state.presets }));
  }
  catch
  {
    // The current browser session still keeps layout changes in memory.
  }
}

function timeCode(time)
{
  const centiseconds = Math.round(Math.max(0, time) * 100);
  const minutes = Math.floor(centiseconds / 6000);
  const seconds = Math.floor(centiseconds / 100) % 60;
  return String(minutes).padStart(2, "0") + ":" +
    String(seconds).padStart(2, "0") + "." + String(centiseconds % 100).padStart(2, "0");
}

function renderCaptions()
{
  const active = ["zh", "ja"].map(track => state.project.tracks[track].find(cue => cue.start <= state.time && cue.end > state.time));
  for (const element of captions)
  {
    if (element.children.length === 0)
    {
      for (const track of ["zh", "ja"])
      {
        const span = document.createElement("span");
        span.className = "caption-" + track;
        element.append(span);
      }
    }
    for (const [index, cue] of active.entries())
    {
      const text = cue && cue.id === selectedCue()?.id && document.activeElement === cueText ? cueText.value : cue?.text;
      editorTools.renderCaption(element.children[index], cue, text ?? "");
    }
  }
}

function updatePlayhead(follow = false)
{
  for (const element of timeDisplays)
  {
    element.textContent = timeCode(state.time);
  }
  byId("playhead").style.left = Math.min(99.95, state.time / duration * 100) + "%";
  renderCaptions();
  if (follow && timeline.clientWidth > timelineScroll.clientWidth && timelineScroll.clientWidth > 0)
  {
    const x = state.time / duration * timeline.clientWidth;
    if (x > timelineScroll.scrollLeft + timelineScroll.clientWidth - 16 || x < timelineScroll.scrollLeft)
    {
      timelineScroll.scrollLeft = x - timelineScroll.clientWidth * .28;
    }
  }
}

function setTime(time, follow = false)
{
  state.time = clamp(time, 0, duration);
  if (video.readyState && Math.abs(video.currentTime - (state.time + sample.origin)) > .002)
  {
    video.currentTime = state.time + sample.origin;
  }
  updatePlayhead(follow);
}

function playButton()
{
  const button = document.querySelector('[data-action="play"]');
  const label = state.playing ? "暂停" : "播放";
  button.setAttribute("aria-label", label);
  button.title = label;
  const icon = button.querySelector("i");
  icon.dataset.icon = state.playing ? "pause" : "play";
  paintIcon(icon);
}

let animationFrame = 0;

function playFrame()
{
  state.time = clamp(video.currentTime - sample.origin, 0, duration);
  updatePlayhead(true);
  if (state.playing)
  {
    animationFrame = requestAnimationFrame(playFrame);
  }
}

function stopPlayback()
{
  if (state.playing || !video.paused)
  {
    state.playing = false;
    video.pause();
    cancelAnimationFrame(animationFrame);
    playButton();
  }
}

function togglePlayback()
{
  if (state.playing)
  {
    stopPlayback();
    return;
  }
  if (state.time >= duration)
  {
    setTime(0, true);
  }
  video.play().catch(() => notify("此浏览器无法播放示例视频"));
}

video.addEventListener("loadedmetadata", () => setTime(state.time, true));
video.addEventListener("play", () =>
{
  state.playing = true;
  playButton();
  cancelAnimationFrame(animationFrame);
  animationFrame = requestAnimationFrame(playFrame);
});
video.addEventListener("pause", stopPlayback);
video.addEventListener("ended", stopPlayback);

function applyLayout()
{
  workspace.style.setProperty("--preview-size", state.layout.width + "%");
  workspace.style.setProperty("--upper-size", state.layout.height + "%");
  upperWorkspace.dataset.swapped = state.layout.swapped;
  upperWorkspace.dataset.inspector = state.layout.inspector;
  byId("width-splitter").setAttribute("aria-valuenow", Math.round(state.layout.width));
  byId("height-splitter").setAttribute("aria-valuenow", Math.round(state.layout.height));
  byId("inspector-toggle").lastChild.textContent = state.layout.inspector ? "隐藏检查器" : "显示检查器";
}

function renderMode()
{
  const compact = state.device === "iphone";
  stage.dataset.mode = compact ? "iphone" : "ipad";
  stage.dataset.phoneSection = state.phoneTab;
  for (const button of document.querySelectorAll("[data-device]"))
  {
    button.setAttribute("aria-pressed", String(button.dataset.device === (compact ? "iphone" : "ipad")));
  }
  const activeTab = compact ? state.phoneTab : state.layout.tab;
  for (const button of document.querySelectorAll("[data-tab]"))
  {
    button.setAttribute("aria-selected", String(button.dataset.tab === (button.closest(".phone-tabs") ? state.phoneTab : state.layout.tab)));
  }
  for (const page of document.querySelectorAll(".editor-page"))
  {
    page.hidden = page.id !== activeTab;
  }
  byId("mode-tip").textContent = compact ? "底部标签切换编辑区，预览保持在上方" : "拖动分隔条，调整预览、编辑区和时间线";
  byId("footer-mode").textContent = compact ? "iPhone 工作区" : "iPad 工作区";
  fitTablet();
  updatePlayhead(true);
}

function fitTablet()
{
  const scale = Math.min(1, (document.documentElement.clientWidth - 24) / 960);
  stage.style.setProperty("--tablet-scale", scale);
}

function makeText(className, text)
{
  const element = document.createElement("span");
  element.className = className;
  element.textContent = text;
  return element;
}

function renderCueList()
{
  const cues = state.project.tracks[state.track];
  const selection = selectedCue();
  const existing = new Map([...cueList.querySelectorAll("[data-cue]")].map(row => [row.dataset.cue, row]));
  const rows = cues.map((cue, index) =>
  {
    let row = existing.get(cue.id);
    if (!row)
    {
      row = document.createElement("button");
      row.type = "button";
      row.className = "cue-row";
      row.dataset.cue = cue.id;
      row.dataset.cueTrack = state.track;
      row.append(makeText("cue-index", ""), makeText("cue-time", ""), makeText("cue-text", ""));
    }
    row.setAttribute("aria-pressed", String(cue === selection));
    row.children[0].textContent = String(index + 1).padStart(2, "0");
    row.children[1].textContent = timeCode(cue.start);
    row.children[2].textContent = cue.text || "空字幕";
    return row;
  });
  if (rows.length === 0)
  {
    rows.push(makeText("empty-list", "该轨道暂无字幕"));
  }
  syncRows(cueList, rows);
  byId("cue-selection").textContent = selection ? "第 " + (cues.indexOf(selection) + 1) + " 条" : "";
  cueText.value = selection?.text ?? "";
  cueStart.value = selection?.start.toFixed(2) ?? "";
  cueEnd.value = selection?.end.toFixed(2) ?? "";
  for (const input of [cueText, cueStart, cueEnd, document.querySelector('[data-action="delete-cue"]')])
  {
    input.disabled = !selection;
  }
  for (const button of document.querySelectorAll("[data-track]"))
  {
    button.setAttribute("aria-pressed", String(button.dataset.track === state.track));
  }
}

function syncRows(container, rows)
{
  for (const child of [...container.children])
  {
    if (!rows.includes(child))
    {
      child.remove();
    }
  }
  rows.forEach((row, index) =>
  {
    const current = container.children[index];
    if (current !== row)
    {
      container.insertBefore(row, current ?? null);
    }
  });
}

function renderClips()
{
  for (const track of ["zh", "ja"])
  {
    const lane = byId("lane-" + track);
    const existing = new Map([...lane.children].map(clip => [clip.dataset.cue, clip]));
    const clips = state.project.tracks[track].map(cue =>
    {
      let button = existing.get(cue.id);
      if (!button)
      {
        button = document.createElement("button");
        button.type = "button";
        button.className = "clip " + track;
        button.dataset.cue = cue.id;
        button.dataset.cueTrack = track;
        button.append(makeText("clip-label", ""));
      }
      button.style.left = cue.start / duration * 100 + "%";
      button.style.width = (cue.end - cue.start) / duration * 100 + "%";
      button.setAttribute("aria-pressed", String(track === state.track && cue.id === state.selections[track]));
      button.title = timeCode(cue.start) + "  " + (cue.text || "空字幕");
      button.firstElementChild.textContent = cue.text || "空字幕";
      return button;
    });
    syncRows(lane, clips);
  }
  const count = Object.values(state.project.tracks).reduce((total, cues) => total + cues.length, 0);
  byId("timeline-count").textContent = "2 条字幕轨道 · " + count + " 个片段";
}

function renderEditing()
{
  renderCueList();
  renderClips();
  const selection = selectedCue();
  byId("timeline-selection").hidden = !selection;
  byId("timeline-selection-text").textContent = selection?.text || "空字幕";
  byId("timeline-selection-time").textContent = selection ? timeCode(selection.start) + " – " + timeCode(selection.end) : "";
  editorTools.render();
  byId("undo-button").disabled = state.past.length === 0;
  byId("redo-button").disabled = state.future.length === 0;
  updatePlayhead();
}

function editProject(edit)
{
  state.past.push(structuredClone(state.project));
  state.future.length = 0;
  edit();
  renderEditing();
}

function restoreProject(history, opposite)
{
  if (history.length === 0)
  {
    return;
  }
  opposite.push(state.project);
  state.project = history.pop();
  for (const track of ["zh", "ja"])
  {
    if (!line(track, state.selections[track]))
    {
      state.selections[track] = state.project.tracks[track][0]?.id;
    }
  }
  renderEditing();
}

function selectTrack(track)
{
  state.track = track;
  renderEditing();
}

function selectCue(track, id)
{
  const cue = line(track, id);
  if (!cue)
  {
    return;
  }
  state.track = track;
  state.selections[track] = id;
  stopPlayback();
  setTime(cue.start + 2 / framesPerSecond, true);
  renderEditing();
  cueList.querySelector('[aria-pressed="true"]')?.scrollIntoView({ block: "nearest", inline: "nearest" });
}

function addCue()
{
  const start = Math.min(Math.round(state.time * framesPerSecond) / framesPerSecond, duration - .5);
  const cue = {
    id: crypto.randomUUID(), start, end: Math.min(duration, start + 2), text: "", rich: [], effects: [],
    appearance: { ...sample.tracks[state.track].cues[0].appearance }
  };
  editProject(() =>
  {
    const cues = state.project.tracks[state.track];
    cues.push(cue);
    cues.sort((first, second) => first.start - second.start);
    state.selections[state.track] = cue.id;
  });
  cueText.focus();
  cueList.querySelector('[aria-pressed="true"]')?.scrollIntoView({ block: "nearest", inline: "nearest" });
}

function deleteCue()
{
  const cues = state.project.tracks[state.track];
  const index = cues.indexOf(selectedCue());
  if (index < 0)
  {
    return;
  }
  editProject(() =>
  {
    cues.splice(index, 1);
    state.selections[state.track] = cues[Math.min(index, cues.length - 1)]?.id;
  });
}

function renderRuler()
{
  const step = state.zoom >= 2 ? 2.5 : state.zoom >= .75 ? 5 : state.zoom >= .5 ? 10 : 20;
  const ruler = byId("ruler");
  ruler.replaceChildren();
  for (let time = 0; time < duration - .5; time += step)
  {
    const stamp = makeText("ruler-mark", timeCode(time).replace(/\.00$/, ""));
    stamp.style.left = time / duration * 100 + "%";
    ruler.append(stamp);
  }
  timeline.style.setProperty("--grid-size", step / duration * 100 + "%");
}

function paintWaveform()
{
  const canvas = byId("waveform");
  const bounds = canvas.getBoundingClientRect();
  if (bounds.width < 1 || bounds.height < 1)
  {
    return;
  }
  const ratio = Math.min(window.devicePixelRatio || 1, 2);
  canvas.width = Math.min(12000, Math.round(bounds.width * ratio));
  canvas.height = Math.round(bounds.height * ratio);
  const context = canvas.getContext("2d");
  const half = bounds.height / 2;
  context.scale(canvas.width / bounds.width, ratio);
  context.strokeStyle = "#659994";
  context.lineWidth = 1;
  context.beginPath();
  const count = Math.ceil(bounds.width / 2.3);
  for (let i = 0; i < count; i++)
  {
    const time = i / count * duration;
    const amplitude = sample.waveform[Math.min(sample.waveform.length - 1, Math.floor(time * 10))] / 255;
    const texture = .62 + .38 * Math.abs(Math.sin(i * 2.73));
    const amp = 1 + (half - 2) * amplitude * texture;
    const x = i * 2.3 + .5;
    context.moveTo(x, half - amp * .83);
    context.lineTo(x, half + amp);
  }
  context.stroke();
}

function updateZoom(zoom)
{
  state.zoom = clamp(zoom, zoomLevels[0], zoomLevels.at(-1));
  timeline.style.setProperty("--timeline-scale", state.zoom * duration / 49);
  byId("zoom-value").value = state.zoom * 100 + "%";
  document.querySelector('[data-action="zoom-out"]').disabled = state.zoom === zoomLevels[0];
  document.querySelector('[data-action="zoom-in"]').disabled = state.zoom === 3;
  renderRuler();
  paintWaveform();
  updatePlayhead(true);
}

function seekPointer(event)
{
  const bounds = timeline.getBoundingClientRect();
  let time = clamp((event.clientX - bounds.left) / bounds.width * duration, 0, duration);
  if (state.snap)
  {
    const points = state.project.tracks[state.track].flatMap(cue => [cue.start, cue.end]);
    const nearest = points.reduce((best, point) => Math.abs(point - time) < Math.abs(best - time) ? point : best, Infinity);
    if (Math.abs(nearest - time) < .25)
    {
      time = nearest;
    }
  }
  setTime(Math.round(time * framesPerSecond) / framesPerSecond);
}

function configureSplitter(element, dimension, minimum, maximum)
{
  let drag;
  const horizontal = dimension === "width";
  const measure = event => horizontal ? event.clientX : event.clientY;

  element.addEventListener("pointerdown", event =>
  {
    if (event.button !== 0 || drag)
    {
      return;
    }
    const direction = horizontal && state.layout.swapped ? -1 : 1;
    const bounds = (horizontal ? upperWorkspace : workspace).getBoundingClientRect();
    drag = { pointer: event.pointerId, start: measure(event), fraction: state.layout[dimension], size: bounds[dimension], direction };
    element.setPointerCapture(event.pointerId);
    element.classList.add("is-dragging");
    event.preventDefault();
  });

  element.addEventListener("pointermove", event =>
  {
    if (drag?.pointer === event.pointerId)
    {
      const change = (measure(event) - drag.start) / drag.size * 100 * drag.direction;
      state.layout[dimension] = clamp(drag.fraction + change, minimum, maximum);
      applyLayout();
    }
  });

  element.addEventListener("lostpointercapture", () =>
  {
    drag = undefined;
    element.classList.remove("is-dragging");
    rememberLayout();
  });

  element.addEventListener("keydown", event =>
  {
    const changes = horizontal ? { ArrowLeft: -3, ArrowRight: 3 } : { ArrowUp: -3, ArrowDown: 3 };
    if (!(event.key in changes))
    {
      return;
    }
    event.preventDefault();
    const direction = horizontal && state.layout.swapped ? -1 : 1;
    state.layout[dimension] = clamp(state.layout[dimension] + changes[event.key] * direction, minimum, maximum);
    applyLayout();
    rememberLayout();
  });
}

function showDialog(name)
{
  const dialog = byId(name + "-dialog");
  if (name === "export")
  {
    dialog.querySelector('select[name="language"]').value = state.track;
    editorTools.showExport("subtitle");
  }
  if (name === "preview")
  {
    const wasPlaying = state.playing;
    byId("full-film-frame").prepend(video);
    if (wasPlaying && video.paused)
    {
      video.play().catch(stopPlayback);
    }
  }
  dialog.showModal();
}

function chooseLayout(layout)
{
  state.layout = { ...layout };
  rememberLayout();
  applyLayout();
  renderMode();
  byId("layout-dialog").close();
}

function renderPresets()
{
  byId("named-presets").replaceChildren(...state.presets.map((preset, index) =>
  {
    const row = document.createElement("div");
    row.className = "saved-layout";
    const load = document.createElement("button");
    load.type = "button";
    load.className = "soft-button";
    load.dataset.preset = String(index);
    load.textContent = preset.name;
    const remove = document.createElement("button");
    remove.type = "button";
    remove.className = "icon-button";
    remove.dataset.removePreset = String(index);
    remove.setAttribute("aria-label", "删除布局 " + preset.name);
    const icon = document.createElement("i");
    icon.dataset.icon = "trash";
    paintIcon(icon);
    remove.append(icon);
    row.append(load, remove);
    return row;
  }));
}

let toastTimer = 0;
function notify(message)
{
  const toast = byId("toast");
  toast.textContent = message;
  toast.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { toast.hidden = true; }, 2400);
}

function previewEffect()
{
  const cue = selectedCue();
  if (cue)
  {
    stopPlayback();
    setTime(cue.start, true);
    togglePlayback();
  }
}

const actions = {
  undo: () => restoreProject(state.past, state.future),
  redo: () => restoreProject(state.future, state.past),
  "open-layout": () => showDialog("layout"),
  "open-export": () => showDialog("export"),
  "open-preview": () => showDialog("preview"),
  "open-media": () => showDialog("media"),
  "close-dialog": button => button.closest("dialog").close(),
  "swap-panels": () =>
  {
    state.layout.swapped = !state.layout.swapped;
    chooseLayout(state.layout);
  },
  "toggle-inspector": () =>
  {
    state.layout.inspector = !state.layout.inspector;
    chooseLayout(state.layout);
  },
  "add-cue": addCue,
  "delete-cue": deleteCue,
  "edit-cue": () =>
  {
    state.phoneTab = "subtitles";
    renderMode();
    cueList.querySelector('[aria-pressed="true"]')?.scrollIntoView({ block: "nearest", inline: "nearest" });
    cueText.focus({ preventScroll: true });
  },
  "preview-effect": previewEffect,
  "step-back": () => { stopPlayback(); setTime(state.time - 1 / framesPerSecond, true); },
  "step-forward": () => { stopPlayback(); setTime(state.time + 1 / framesPerSecond, true); },
  play: togglePlayback,
  snap: button =>
  {
    state.snap = !state.snap;
    button.setAttribute("aria-pressed", state.snap);
  },
  "zoom-in": () => updateZoom(zoomLevels[zoomLevels.indexOf(state.zoom) + 1]),
  "zoom-out": () => updateZoom(zoomLevels[zoomLevels.indexOf(state.zoom) - 1]),
  "reset-zoom": () => { updateZoom(1); notify("时间线已恢复为 100%"); }
};

document.addEventListener("click", event =>
{
  const button = event.target.closest("button");
  if (!button)
  {
    return;
  }
  const data = button.dataset;
  if (data.action)
  {
    actions[data.action](button);
  }
  else if (data.device)
  {
    state.device = data.device;
    renderMode();
  }
  else if (data.tab)
  {
    if (button.closest(".phone-tabs"))
    {
      state.phoneTab = data.tab;
    }
    else
    {
      state.layout.tab = data.tab;
      rememberLayout();
    }
    renderMode();
  }
  else if (data.track)
  {
    selectTrack(data.track);
  }
  else if (data.cue)
  {
    selectCue(data.cueTrack, data.cue);
  }
  else if (data.preset)
  {
    chooseLayout(builtInLayouts[data.preset] ?? state.presets[Number(data.preset)].layout);
  }
  else if (data.removePreset)
  {
    state.presets.splice(Number(data.removePreset), 1);
    rememberLayout();
    renderPresets();
  }
});

document.addEventListener("keydown", event =>
{
  const tab = event.target.closest('[role="tab"]');
  if (tab && ["ArrowLeft", "ArrowRight", "Home", "End"].includes(event.key))
  {
    const tabs = [...tab.closest('[role="tablist"]').querySelectorAll('[role="tab"]')];
    const step = event.key === "ArrowRight" ? 1 : -1;
    const index = event.key === "Home" ? 0 : event.key === "End" ? tabs.length - 1 : (tabs.indexOf(tab) + step + tabs.length) % tabs.length;
    event.preventDefault();
    tabs[index].focus();
    tabs[index].click();
  }
});

cueText.addEventListener("input", renderCaptions);
function commitCueText()
{
  const cue = selectedCue();
  if (cue && cue.text !== cueText.value)
  {
    editProject(() => { editorTools.replaceText(cue, cueText.value); });
  }
}

cueText.addEventListener("change", commitCueText);
cueText.addEventListener("blur", commitCueText);

for (const [input, field] of [[cueStart, "start"], [cueEnd, "end"]])
{
  input.addEventListener("change", () =>
  {
    const cue = selectedCue();
    const number = Number(input.value.trim().replace(",", "."));
    if (!cue || !input.value.trim() || !Number.isFinite(number))
    {
      renderEditing();
      return;
    }
    const minimum = field === "start" ? 0 : cue.start + 1 / framesPerSecond;
    const maximum = field === "start" ? cue.end - 1 / framesPerSecond : duration;
    const value = clamp(Math.round(number * framesPerSecond) / framesPerSecond, minimum, maximum);
    if (Math.abs(value - cue[field]) > .001)
    {
      editProject(() =>
      {
        cue[field] = value;
        state.project.tracks[state.track].sort((first, second) => first.start - second.start);
      });
    }
    else
    {
      renderEditing();
    }
  });
}

const ruler = byId("ruler");
ruler.addEventListener("pointerdown", event =>
{
  if (event.button === 0)
  {
    ruler.setPointerCapture(event.pointerId);
    stopPlayback();
    seekPointer(event);
  }
});
ruler.addEventListener("pointermove", event =>
{
  if (ruler.hasPointerCapture(event.pointerId))
  {
    seekPointer(event);
  }
});
ruler.addEventListener("keydown", event =>
{
  if (["ArrowLeft", "ArrowRight"].includes(event.key))
  {
    event.preventDefault();
    stopPlayback();
    setTime(state.time + (event.key === "ArrowRight" ? 1 : -1) / framesPerSecond, true);
  }
});
for (const area of [byId("waveform"), byId("lane-zh"), byId("lane-ja")])
{
  area.addEventListener("click", event =>
  {
    if (!event.target.closest("[data-cue]"))
    {
      stopPlayback();
      seekPointer(event);
    }
  });
}

byId("save-preset").addEventListener("submit", event =>
{
  event.preventDefault();
  const name = new FormData(event.currentTarget).get("preset").trim();
  if (name)
  {
    state.presets = state.presets.filter(preset => preset.name !== name);
    state.presets.push({ name, layout: { ...state.layout } });
    rememberLayout();
    event.currentTarget.reset();
    renderPresets();
  }
});

function srtTime(seconds)
{
  const total = Math.round(seconds * 1000);
  const hours = Math.floor(total / 3600000);
  const minutes = Math.floor(total / 60000) % 60;
  const remainder = Math.floor(total / 1000) % 60;
  return [hours, minutes, remainder].map(value => String(value).padStart(2, "0")).join(":") +
    "," + String(total % 1000).padStart(3, "0");
}

byId("export-form").addEventListener("submit", event =>
{
  event.preventDefault();
  const track = new FormData(event.currentTarget).get("language");
  const cues = state.project.tracks[track].filter(cue => cue.text.trim());
  if (cues.length === 0)
  {
    event.currentTarget.closest("dialog").close();
    notify("选中的轨道没有可导出的字幕");
    return;
  }
  const content = cues.map((cue, index) =>
    (index + 1) + "\r\n" + srtTime(cue.start) + " --> " + srtTime(cue.end) + "\r\n" + cue.text
  ).join("\r\n\r\n") + "\r\n";
  const url = URL.createObjectURL(new Blob(["\uFEFF", content], { type: "text/plain;charset=utf-8" }));
  const link = document.createElement("a");
  link.href = url;
  link.download = sample.title + "." + track + ".srt";
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
  event.currentTarget.closest("dialog").close();
  notify("字幕已生成");
});

byId("preview-dialog").addEventListener("close", () =>
{
  const wasPlaying = state.playing;
  byId("film-frame").prepend(video);
  if (wasPlaying && video.paused)
  {
    video.play().catch(stopPlayback);
  }
});

for (const title of document.querySelectorAll("[data-project-title]"))
{
  title.textContent = sample.title;
}
byId("project-duration").textContent = timeCode(duration).slice(0, 5);
byId("media-source").textContent = sample.sourceName;
editorTools.initialize();
document.querySelectorAll("i[data-icon]").forEach(paintIcon);
window.addEventListener("resize", fitTablet);
new ResizeObserver(paintWaveform).observe(timelineScroll);
configureSplitter(byId("width-splitter"), "width", 31, 72);
configureSplitter(byId("height-splitter"), "height", 43, 69);
applyLayout();
renderMode();
renderPresets();
renderEditing();
updateZoom(1);
