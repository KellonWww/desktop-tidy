(() => {
  "use strict";
  const $ = (id) => document.getElementById(id);
  const bridge = window.chrome?.webview;
  const noteWindowId = new URLSearchParams(location.search).get("noteWindow") || "";
  const windowMode = /^[a-f0-9]{32}$/i.test(noteWindowId);
  let closingAfterSave = false, detachAfterSave = false, windowOpened = false;
  const edgeMode = new URLSearchParams(location.search).get("notesEdge") === "1";
  // Separate surface keys avoid one window overwriting another window's unsaved work.
  const storagePrefix = "desktop-tidy.notes." + (windowMode ? "note-" + noteWindowId : edgeMode ? "edge" : "workspace");
  let reading = "";
  let editingRevision = "", deletingRevision = "", lastInteraction = null, lastModal = null;
  let notes = [], filter = "all", editing = "", deleting = "", pending = null, loadError = "";
  let query = "", showCompleted = false, editorBaseline = "", draftFault = false, quickFault = false;
  let drafts = readLocal("drafts", {}), quick = readLocal("quick", { text: "", todo: true });

  function readLocal(name, fallback) {
    try {
      const raw = localStorage.getItem(storagePrefix + "." + name);
      if (!raw) return fallback;
      const value = JSON.parse(raw);
      if (!value || typeof value !== "object" || Array.isArray(value)) throw new Error("草稿格式无效");
      if (name === "quick" && (typeof value.text !== "string" || value.text.length > 50000 || typeof value.todo !== "boolean")) throw new Error("快速草稿无效");
      if (name === "drafts" && Object.entries(value).some(([key, item]) =>
        (key !== "new" && !/^[a-f0-9]{32}$/i.test(key)) || !item || typeof item.title !== "string" || item.title.length > 80 ||
        typeof item.text !== "string" || item.text.length > 50000 || typeof item.todo !== "boolean" || typeof item.revision !== "string")) throw new Error("编辑草稿无效");
      return value;
    } catch (error) {
      console.warn("Notes draft read failed", error);
      if (name === "drafts") draftFault = true; else quickFault = true;
      return fallback;
    }
  }
  function writeLocal(name, value) {
    if ((name === "drafts" && draftFault) || (name === "quick" && quickFault)) return false;
    try {
      const serialized = JSON.stringify(value);
      localStorage.setItem(storagePrefix + "." + name, serialized);
      bridge?.postMessage({ command: "saveDraft", name, value: serialized });
      return true;
    }
    catch (error) { console.warn("Notes draft write failed", error); return false; }
  }
  function node(tag, className, text) {
    const value = document.createElement(tag);
    if (className) value.className = className;
    if (text !== undefined) value.textContent = text;
    return value;
  }
  // Plain-text tokens only: never interpret a note as HTML or change its stored value.
  const syntaxTokens = /(`[^`\n]+`)|(https?:\/\/[^\s<>]+)|(\/\/[^\n]*|#[^\n]*)|("(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])*')|(\*\*[^*\n]+\*\*)|\b(TODO|FIXME|NOTE|WARNING|SELECT|FROM|WHERE|JOIN|LEFT|RIGHT|INNER|OUTER|ON|AND|OR|NOT|NULL|INSERT|INTO|VALUES|UPDATE|SET|DELETE|ORDER|BY|GROUP|LIMIT|AS|DISTINCT|CREATE|TABLE|public|private|protected|class|interface|static|final|void|return|if|else|for|while|try|catch|throw|throws|new|const|let|var|function|async|await|import|export|true|false|null|undefined|def|in|is|None|True|False)\b|\b(\d+(?:\.\d+)?)\b/g;
  function highlight(target, text, allowLinks = false) {
    const fragment = document.createDocumentFragment();
    let offset = 0;
    for (const match of text.matchAll(syntaxTokens)) {
      fragment.append(document.createTextNode(text.slice(offset, match.index)));
      const kind = match[1] ? "code" : match[2] ? "link" : match[3] ? "comment" : match[4] ? "string" : match[5] ? "emphasis" : match[6] ? "keyword" : "number";
      const span = node("span", "note-syntax-" + kind, match[0]);
      if (allowLinks && kind === "link") {
        span.dataset.url = match[0];
        span.title = "按住 Ctrl 点击在浏览器中打开";
      }
      fragment.append(span);
      offset = match.index + match[0].length;
    }
    fragment.append(document.createTextNode(text.slice(offset)));
    target.replaceChildren(fragment);
  }
  function syncEditorHighlight() {
    const input = $("note-text"), backdrop = $("note-highlight");
    highlight(backdrop, input.value + "\n");
    backdrop.scrollTop = input.scrollTop;
    backdrop.scrollLeft = input.scrollLeft;
  }
  function keepNoteWindowVisible(dialog) {
    if (!dialog.open || windowMode) return;
    const gap = 8, viewportWidth = window.innerWidth, viewportHeight = window.innerHeight;
    const rect = dialog.getBoundingClientRect();
    const width = Math.min(rect.width, Math.max(1, viewportWidth - gap * 2));
    const height = Math.min(rect.height, Math.max(1, viewportHeight - gap * 2));
    const left = Math.max(gap, Math.min(rect.left, viewportWidth - width - gap));
    const top = Math.max(gap, Math.min(rect.top, viewportHeight - height - gap));
    dialog.style.position = "fixed"; dialog.style.inset = "auto"; dialog.style.margin = "0";
    dialog.style.left = left + "px"; dialog.style.top = top + "px";
    if (rect.width > width) dialog.style.width = width + "px";
    if (rect.height > height) dialog.style.height = height + "px";
  }
  function wireNoteWindow(dialog) {
    const header = dialog.querySelector(".dialog-header");
    const resize = button("", "调整便签窗口大小", () => {}); resize.className = "note-window-resize";
    resize.type = "button"; resize.title = "拖动调整窗口大小"; resize.setAttribute("aria-label", "调整便签窗口大小");
    dialog.append(resize);
    const begin = (event, resizing) => {
      if (event.button !== 0 || (!resizing && event.target.closest("button,input,select,textarea,a"))) return;
      const rect = dialog.getBoundingClientRect(), pointer = event.currentTarget;
      const startX = event.clientX, startY = event.clientY;
      const minWidth = Math.min(360, Math.max(1, window.innerWidth - 16));
      const minHeight = Math.min(260, Math.max(1, window.innerHeight - 16));
      dialog.style.position = "fixed"; dialog.style.inset = "auto"; dialog.style.margin = "0";
      dialog.style.left = rect.left + "px"; dialog.style.top = rect.top + "px";
      if (resizing) { dialog.style.width = rect.width + "px"; dialog.style.height = rect.height + "px"; }
      dialog.classList.add(resizing ? "note-window-resizing" : "note-window-moving");
      event.preventDefault(); pointer.setPointerCapture(event.pointerId);
      const move = (next) => {
        if (next.pointerId !== event.pointerId) return;
        if (resizing) {
          const width = Math.max(minWidth, Math.min(rect.width + next.clientX - startX, window.innerWidth - rect.left - 8));
          const height = Math.max(minHeight, Math.min(rect.height + next.clientY - startY, window.innerHeight - rect.top - 8));
          dialog.style.width = width + "px"; dialog.style.height = height + "px";
        } else {
          const left = Math.max(8, Math.min(rect.left + next.clientX - startX, window.innerWidth - rect.width - 8));
          const top = Math.max(8, Math.min(rect.top + next.clientY - startY, window.innerHeight - rect.height - 8));
          dialog.style.left = left + "px"; dialog.style.top = top + "px";
        }
      };
      const end = (next) => {
        if (next.pointerId !== event.pointerId) return;
        pointer.removeEventListener("pointermove", move); pointer.removeEventListener("pointerup", end); pointer.removeEventListener("pointercancel", end);
        dialog.classList.remove("note-window-moving", "note-window-resizing");
        if (pointer.hasPointerCapture(event.pointerId)) pointer.releasePointerCapture(event.pointerId);
        keepNoteWindowVisible(dialog);
      };
      pointer.addEventListener("pointermove", move); pointer.addEventListener("pointerup", end); pointer.addEventListener("pointercancel", end);
    };
    header.title = "按住拖动窗口";
    header.addEventListener("pointerdown", (event) => begin(event, false));
    resize.addEventListener("pointerdown", (event) => begin(event, true));
  }
  if (!windowMode) [$("note-reader"), $("note-editor")].forEach(wireNoteWindow);
  window.addEventListener("resize", () => [$("note-reader"), $("note-editor")].forEach(keepNoteWindowVisible));

  function applyFontSize(size) {
    if (!Number.isInteger(size) || size < 12 || size > 32) return;
    document.documentElement.style.setProperty("--note-font-size", size + "px");
    document.querySelectorAll(".note-font-size").forEach((select) => { select.value = String(size); });
    syncEditorHighlight();
  }
  document.querySelectorAll(".note-font-size").forEach((select) => {
    for (let size = 12; size <= 32; size++) {
      const option = node("option", "", size + " px"); option.value = String(size); select.append(option);
    }
    select.value = "16";
    select.addEventListener("change", () => {
      if (bridge) bridge.postMessage({ command: "noteFontSize", value: select.value });
      else applyFontSize(Number(select.value));
    });
  });
  function button(text, label, click) {
    const value = node("button", "note-action", text);
    value.type = "button"; value.setAttribute("aria-label", label); value.title = label;
    value.addEventListener("click", click); return value;
  }
  function iconButton(control, name) {
    const paths = {
      pin: "M9 3h6l-1 5 4 4v2H6v-2l4-4-1-5ZM12 14v7",
      trash: "M4 6h16M9 6V3h6v3M6 6l1 15h10l1-15M10 10v7M14 10v7",
      grip: "M9 5v.01M15 5v.01M9 12v.01M15 12v.01M9 19v.01M15 19v.01"
    };
    const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    svg.setAttribute("viewBox", "0 0 24 24"); svg.setAttribute("aria-hidden", "true");
    const path = document.createElementNS(svg.namespaceURI, "path"); path.setAttribute("d", paths[name]);
    svg.append(path); control.replaceChildren(svg); control.classList.add("icon-button");
  }
  function dockLabel(status, side) {
    const names = { Left: "左侧", Right: "右侧", Top: "顶部", Bottom: "底部" };
    if (status.includes("松手吸附")) return status.split("（")[0].split(" · ")[0];
    if (status.includes("不在")) return "此屏幕不可停靠";
    return "已吸附" + (names[side] || "左侧");
  }
  function showNotes(show) {
    if (edgeMode) show = true;
    document.body.classList.toggle("show-notes", show);
    $("notes-view").hidden = !show;
    $("notes-nav").classList.toggle("active", show);
    $("notes-nav").setAttribute("aria-pressed", String(show));
    $("all").classList.toggle("active", !show);
    $("view-name").textContent = show ? "便签" : "全部图标";
    if (show) { $("scroll").scrollTop = 0; bridge?.postMessage({ command: "syncNotes" }); }
  }
  function refreshDrafts() {
    const count = Object.keys(drafts).length;
    $("note-drafts").hidden = !count && !draftFault;
    $("note-drafts-summary").textContent = draftFault ? "本地草稿读取失败，原草稿未覆盖。请先保存或复制当前内容。" : `${count} 份草稿`;
    $("note-restore").hidden = !count;
  }
  function editorValue() {
    return { title: $("note-title").value, text: $("note-text").value, todo: $("note-todo").checked, revision: editingRevision };
  }
  function persistEditor() {
    const value = editorValue(), key = editing || "new";
    const clean = JSON.stringify(value) === editorBaseline || (!editing && !value.title.trim() && !value.text.trim());
    const next = { ...drafts };
    if (clean) delete next[key]; else next[key] = { ...value, updated: Date.now() };
    const saved = writeLocal("drafts", next);
    if (saved) drafts = next;
    $("note-draft-status").textContent = !saved ? "草稿备份失败，请保存便签或复制内容；暂不关闭编辑。" : clean ? "" : "草稿已备份";
    refreshDrafts(); return clean || saved;
  }
  function clearEditorDraft() {
    const next = { ...drafts }; delete next[editing || "new"];
    if (writeLocal("drafts", next)) { drafts = next; refreshDrafts(); return true; }
    $("note-draft-status").textContent = "草稿清理失败，便签数据不受影响；下次可能仍提示恢复。";
    return false;
  }
  function persistQuick() {
    quick = { text: $("quick-note").value, todo: $("quick-todo").checked };
    const saved = writeLocal("quick", quick);
    $("quick-draft-status").textContent = !saved ? "草稿备份失败，请点击「记下来」保存；不要退出应用。" : quick.text.trim() ? "草稿已备份" : "";
    syncInteraction(); return saved;
  }
  function render() {
    const completed = notes.filter((note) => note.IsTodo && note.Completed).length;
    const todos = notes.filter((note) => note.IsTodo).length;
    const pending = todos - completed;
    $("notes-summary").textContent = pending ? `${pending} 项待办` : "";
    $("notes-summary").hidden = pending === 0;
    if (loadError) $("notes-status").textContent = loadError;
    document.querySelectorAll("[data-note-filter]").forEach((item) => item.setAttribute("aria-pressed", String(item.dataset.noteFilter === filter)));
    const visible = notes.filter((note) => (!query || `${note.Title}\n${note.Text}`.toLocaleLowerCase().includes(query)) && (filter === "all" ||
      (filter === "text" && !note.IsTodo) || (filter === "pending" && note.IsTodo && !note.Completed) || (filter === "done" && note.IsTodo && note.Completed)));
    const active = document.activeElement;
    const focusedId = active?.closest("[data-note-id]")?.dataset.noteId;
    const focusedAction = active?.dataset.noteAction;
    const grid = $("notes-grid"); grid.replaceChildren();
    let displayed = 0;
    for (const note of visible.slice().reverse().sort((a, b) => Number(Boolean(b.IsPinned)) - Number(Boolean(a.IsPinned)))) {
      const card = node("article", "note-card" + (note.Completed ? " completed" : "") + (note.IsPinned ? " pinned" : ""));
      card.dataset.noteId = note.Id;
      card.hidden = filter === "all" && !query && !showCompleted && note.IsTodo && note.Completed;
      if (!card.hidden) displayed++;
      const header = node("div", "note-card-header");
      // Plain notes need no type label; pinned, task, and external file states remain visible.
      if (note.IsPinned || note.IsTodo || note.IsExternal) {
        const labels = [];
        if (note.IsPinned) labels.push("置顶");
        if (note.IsTodo) labels.push(note.Completed ? "已完成" : "待办");
        if (note.IsExternal) labels.push("外部文件");
        header.append(node("span", "note-kind", labels.join(" / ")));
      }
      if (note.IsTodo) {
        const label = node("label", "note-check"), check = node("input");
        check.type = "checkbox"; check.checked = note.Completed; check.dataset.noteAction = "toggle";
        check.setAttribute("aria-label", (note.Completed ? "标记未完成：" : "标记完成：") + (note.Title || note.Text));
        check.addEventListener("change", () => request("toggleTodo", { id: note.Id, revision: note.Updated }));
        label.title = note.Completed ? "标记未完成" : "标记完成";
        label.append(check, node("span", "sr-only", note.Completed ? "已完成" : "完成")); header.append(label);
      }
      card.append(header);
      const preview = node("div", "note-preview");
      preview.tabIndex = 0; preview.setAttribute("role", "button"); preview.dataset.noteAction = "read";
      preview.setAttribute("aria-label", "放大阅读：" + (note.Title || note.Text.slice(0, 40)));
      preview.setAttribute("aria-haspopup", "dialog");
      if (note.Title) preview.append(node("h2", "note-title", note.Title));
      if (note.Text) {
        const body = node("p", "note-body"); highlight(body, note.Text); preview.append(body);
      }
      preview.title = "点击阅读全文";
      preview.addEventListener("click", () => { if (!window.getSelection()?.toString()) openReader(note); });
      preview.addEventListener("keydown", (event) => {
        if (event.key === "Enter" || event.key === " ") { event.preventDefault(); openReader(note); }
      });
      card.append(preview);
      const actions = node("div", "note-actions");
      const copy = button("复制", "复制便签文本", () => request("copyNote", { id: note.Id })); copy.dataset.noteAction = "copy";
      const pin = button(note.IsPinned ? "取消置顶" : "置顶", note.IsPinned ? "取消置顶便签" : "置顶便签", () => request("togglePin", { id: note.Id, revision: note.Updated }));
      iconButton(pin, "pin");
      pin.dataset.noteAction = "pin"; pin.setAttribute("aria-pressed", String(Boolean(note.IsPinned)));
      const remove = button("删除", "删除便签", () => {
        deleting = note.Id; deletingRevision = note.Updated;
        $("note-delete-title").textContent = note.IsExternal ? "从便签移除这个外部文件？" : "删除这条便签？";
        $("note-delete-dialog").querySelector(".dialog-caption").textContent = note.IsExternal
          ? "仅从便签列表取消关联，磁盘上的原文件不会被删除。"
          : "会同步删除对应的 .txt 文件（历史备份中仍可找回），请确认不再需要。";
        $("note-delete-confirm").textContent = note.IsExternal ? "确认移除" : "确认删除";
        $("note-delete-dialog").showModal(); syncInteraction();
      });
      iconButton(remove, "trash");
      remove.dataset.noteAction = "delete";
      const secondary = node("div", "note-secondary-actions"); secondary.append(copy, pin, remove);
      actions.append(secondary); card.append(actions); grid.append(card);
    }
    $("notes-completed").hidden = filter !== "all" || Boolean(query) || completed === 0;
    $("notes-completed").textContent = `${showCompleted ? "收起" : "展开"}已完成（${completed}）`;
    $("notes-completed").setAttribute("aria-expanded", String(showCompleted));
    $("notes-empty").hidden = displayed > 0 || Boolean(loadError);
    $("notes-empty").querySelector("h2").textContent = query ? "没有匹配的便签" : notes.length ? "暂无便签" : "还没有便签";
    $("notes-empty-create").textContent = "＋ 新建便签";
    if ($("note-reader").open) refreshReader();
    refreshDrafts(); setBusy();
    if (focusedId && focusedAction) {
      const target = [...grid.querySelectorAll("[data-note-id]")].find((item) => item.dataset.noteId === focusedId && !item.hidden);
      target?.querySelector(`[data-note-action="${focusedAction}"]`)?.focus({ preventScroll: true });
      if (!target) document.querySelector(`[data-note-filter="${filter}"]`).focus({ preventScroll: true });
    }
  }
  // Reading must not pin the drawer open during pointer hover-out; editing and in-flight operations remain hover-protected,
  // while open dialogs keep the edge drawer solid so underlying windows do not bleed through.
  function syncInteraction() {
    const modalOpen = Boolean($("note-editor").open || $("note-delete-dialog").open);
    const active = Boolean(pending || ($("note-editor").open && !$("note-editor").classList.contains("note-reading")) || $("note-delete-dialog").open || (document.activeElement?.closest("#quick-note-form") && $("quick-note").value.trim()));
    if (edgeMode && active !== lastInteraction) { lastInteraction = active; bridge?.postMessage({ command: "notesInteraction", value: String(active) }); }
    if (edgeMode && modalOpen !== lastModal) { lastModal = modalOpen; bridge?.postMessage({ command: "notesModal", value: String(modalOpen) }); }
  }
  function setBusy() {
    syncInteraction();
    document.querySelectorAll("#notes-view button:not([data-note-filter]), #notes-grid input, #quick-note-form textarea, #quick-note-form input, #note-form input, #note-form textarea, #note-form button, #note-delete-dialog button").forEach((item) => { item.disabled = Boolean(pending) || Boolean(loadError); });
    for (const id of ["note-close", "note-cancel", "note-discard", "note-delete-cancel", "note-copy-draft"]) $(id).disabled = Boolean(pending);
    $("note-save").textContent = pending?.command === "saveNote" ? "正在保存…" : "保存";
    $("note-start-edit").disabled = Boolean(pending) || Boolean(loadError) || Boolean(editing && !notes.some((note) => note.Id === editing));
  }
  function request(command, extra, source = "editor") {
    if (pending || (loadError && command !== "copyDraft")) return;
    if (!bridge) { $("notes-status").textContent = "便签需要在桌面应用中使用。"; return; }
    // Disabling an input during save drops browser focus; remember the caret for Ctrl+S.
    const active = document.activeElement;
    const focus = active?.matches("#note-title, #note-text") ? { input: active, start: active.selectionStart, end: active.selectionEnd, direction: active.selectionDirection } : null;
    pending = { command, request: crypto.randomUUID(), source, focus, saveAsCopy: command === "saveNote" && source === "editor" && Boolean(editing) && extra.id === "" };
    $("note-error").textContent = ""; $("notes-status").textContent = "正在处理…"; setBusy();
    bridge.postMessage({ command, request: pending.request, ...extra });
  }
  function refreshReader() {
    const note = notes.find((item) => item.Id === reading);
    $("note-reader-title").textContent = note?.Title || (note ? "便签全文" : "便签已删除");
    highlight($("note-reader-body"), note?.Text || (note ? "这条便签只有标题。" : "这条便签已在另一处删除。"), Boolean(note?.Text));
    $("note-reader-edit").disabled = !note || Boolean(pending) || Boolean(loadError);
  }
  // Reading and editing share one dialog, preserving its size and position on entry.
  function openReader(note) { openEditor(note, undefined, true); }
  function isEditorDirty() { return JSON.stringify(editorValue()) !== editorBaseline; }
  function refreshInlinePreview() {
    $("note-inline-title").textContent = $("note-title").value || "无标题便签";
    highlight($("note-inline-body"), $("note-text").value || "双击这里写点内容…", Boolean($("note-text").value));
  }
  function enterInlineEdit(field = "note-text", offset = null) {
    if (pending || loadError || (editing && !notes.some((note) => note.Id === editing))) return;
    $("note-editor").classList.remove("note-reading"); $("note-inline-preview").hidden = true;
    $("note-editor-title").textContent = editing ? "编辑便签" : "新建便签";
    const input = $(field); input.focus();
    if (offset !== null) input.setSelectionRange(offset, offset);
    syncEditorHighlight(); syncInteraction();
  }
  for (const id of ["note-inline-body", "note-reader-body"]) {
    $(id).addEventListener("click", (event) => {
      if (!event.ctrlKey || window.getSelection()?.toString()) return;
      const link = event.target.closest(".note-syntax-link[data-url]");
      if (!link) return;
      event.preventDefault();
      bridge?.postMessage({ command: "openUrl", url: link.dataset.url });
    });
  }
  // Drag selection and single clicks stay in reading mode; double-clicking switches to editing at that position.
  for (const [id, field] of [["note-inline-title", "note-title"], ["note-inline-body", "note-text"]]) {
    const target = $(id);
    target.addEventListener("dblclick", (event) => {
      let offset = 0;
      const caret = document.caretRangeFromPoint?.(event.clientX, event.clientY);
      if (caret && target.contains(caret.startContainer)) {
        const range = document.createRange(); range.selectNodeContents(target); range.setEnd(caret.startContainer, caret.startOffset); offset = range.toString().length;
      }
      window.getSelection()?.removeAllRanges();
      enterInlineEdit(field, Math.min(offset, $(field).value.length));
    });
    target.addEventListener("keydown", (event) => { if (event.key === "Enter" || event.key === "F2") { event.preventDefault(); enterInlineEdit(field); } });
  }
  function openEditor(note, restoredKey, readingOnly = false) {
    if (pending || loadError || $("note-editor").open) return;
    editing = restoredKey === undefined ? note?.Id || "" : restoredKey === "new" ? "" : restoredKey;
    editingRevision = note?.Updated || "";
    $("note-editor-title").textContent = editing ? "编辑便签" : "新建便签";
    $("note-title").value = note?.Title || ""; $("note-text").value = note?.Text || ""; $("note-todo").checked = note?.IsTodo || false;
    editorBaseline = JSON.stringify(editorValue());
    const draft = drafts[editing || "new"];
    if (draft) {
      editingRevision = draft.revision; $("note-title").value = draft.title; $("note-text").value = draft.text; $("note-todo").checked = draft.todo;
    }
    $("note-length").textContent = `${$("note-text").value.length} / 50000`;
    $("note-error").textContent = ""; $("note-draft-status").textContent = draft ? "已恢复本机草稿，尚未保存便签。" : "";
    $("note-conflict").hidden = true;
    const read = readingOnly && !draft;
    if (read) $("note-editor-title").textContent = "便签全文";
    $("note-editor").classList.toggle("note-reading", read); $("note-inline-preview").hidden = !read;
    $("note-detach").disabled = !editing;
    $("note-reveal-file").hidden = !note?.FilePath;
    $("note-reveal-file").title = note?.FilePath ? "在文件夹中定位：" + note.FilePath : "";
    refreshInlinePreview(); setBusy();
    $("note-editor").showModal(); keepNoteWindowVisible($("note-editor")); syncEditorHighlight(); syncInteraction(); (read ? $("note-inline-body") : $("note-text")).focus();
    if (draft && editing && (!note || note.Updated !== editingRevision)) showConflict();
  }
  function showConflict() {
    const latest = notes.find((note) => note.Id === editing);
    $("note-conflict").hidden = false;
    $("note-latest").textContent = latest ? [latest.Title, latest.Text].filter(Boolean).join("\n\n") : "这条便签已被删除。你的草稿仍可复制或另存。";
  }
  function requestWindowClose(dock = false) {
    if (!windowOpened) { bridge?.postMessage({ command: "finishNoteWindowClose" }); return; }
    if (pending) { bridge?.postMessage({ command: "cancelNoteWindowClose" }); return; }
    if (!persistEditor()) { bridge?.postMessage({ command: "cancelNoteWindowClose" }); return; }
    bridge?.postMessage({ command: "requestNoteWindowClose", dirty: String(isEditorDirty()), dock: String(dock) });
  }
  function closeEditor() {
    if (windowMode) requestWindowClose();
    else if (!pending && persistEditor()) $("note-editor").close();
  }
  function submitEditor(asCopy = false) {
    const title = $("note-title").value.trim(), text = $("note-text").value.trim();
    if (!title && !text) {
      $("note-error").textContent = "标题和内容至少写一项。"; enterInlineEdit();
      detachAfterSave = false;
      if (closingAfterSave) { closingAfterSave = false; bridge?.postMessage({ command: "cancelNoteWindowClose" }); }
      return;
    }
    if (pending) return;
    if (!asCopy && editing && !isEditorDirty()) {
      $("note-draft-status").textContent = "已保存";
      if (closingAfterSave) bridge?.postMessage({ command: "finishNoteWindowClose" });
      return;
    }
    persistEditor();
    request("saveNote", { id: asCopy ? "" : editing, revision: asCopy ? "" : editingRevision, title, text, todo: String($("note-todo").checked) });
  }
  $("quick-note").value = quick.text; $("quick-todo").checked = quick.todo;
  $("quick-draft-status").textContent = quickFault ? "本地快速草稿读取失败，原草稿未覆盖。" : quick.text ? "已恢复快速记录草稿，点击「记下来」保存。" : "";
  $("quick-note").addEventListener("input", persistQuick); $("quick-todo").addEventListener("change", persistQuick);
  // Collapse after pointer activation, not on blur: moving the list mid-click causes mis-hits.
  let pointerActive = false;
  const settleCapture = () => {
    pointerActive = false;
    $("quick-note-form").classList.toggle("capture-expanded", $("quick-note-form").contains(document.activeElement));
  };
  document.addEventListener("pointerdown", () => { pointerActive = true; }, true);
  document.addEventListener("pointerup", () => setTimeout(settleCapture, 0), true);
  document.addEventListener("pointercancel", () => setTimeout(settleCapture, 0), true);
  $("quick-note-form").addEventListener("focusin", () => { if (!pointerActive) $("quick-note-form").classList.add("capture-expanded"); syncInteraction(); });
  $("quick-note-form").addEventListener("focusout", () => { if (!pointerActive) setTimeout(settleCapture, 0); });
  $("quick-note-form").addEventListener("focusout", () => queueMicrotask(syncInteraction));
  $("quick-note").addEventListener("keydown", (event) => {
    if (event.key !== "Enter" || event.shiftKey || event.isComposing || event.keyCode === 229) return;
    event.preventDefault(); $("quick-note-form").requestSubmit();
  });
  $("quick-note-form").addEventListener("submit", (event) => {
    event.preventDefault(); const text = $("quick-note").value.trim();
    if (!text) { $("quick-draft-status").textContent = "先写下一点内容。"; $("quick-note").focus(); return; }
    request("saveNote", { id: "", revision: "", title: "", text, todo: String($("quick-todo").checked) }, "quick");
  });
  $("quick-expand").addEventListener("click", () => {
    if (pending || loadError || $("note-editor").open) return;
    const text = $("quick-note").value, todo = $("quick-todo").checked;
    if (text.trim() && drafts.new) {
      $("quick-draft-status").textContent = "已有未保存的新建草稿，请先点击「继续编辑」处理后再展开。";
      $("note-restore")?.focus();
      return;
    }
    $("quick-note").value = ""; persistQuick();
    openEditor(null);
    if (text.trim()) {
      $("note-text").value = text;
      $("note-length").textContent = `${text.length} / 50000`;
      $("note-todo").checked = todo;
      syncEditorHighlight(); persistEditor();
    }
    $("note-text").focus();
  });
  $("notes-search").addEventListener("input", () => { query = $("notes-search").value.trim().toLocaleLowerCase(); render(); });
  $("notes-completed").addEventListener("click", () => { showCompleted = !showCompleted; render(); });
  $("note-restore").addEventListener("click", () => {
    const key = Object.keys(drafts).sort((a, b) => (drafts[b].updated || 0) - (drafts[a].updated || 0))[0];
    if (key) openEditor(notes.find((note) => note.Id === key), key);
  });
  $("edge-notes-toggle").addEventListener("click", () => bridge?.postMessage({ command: "toggleEdgeNotes" }));
  for (const id of ["edge-delay", "edge-screen"]) $(id).addEventListener("change", () => bridge?.postMessage({ command: "configureEdgeNotes", delay: Number($("edge-delay").value), screen: $("edge-screen").value }));
  $("edge-pause").addEventListener("click", () => bridge?.postMessage({ command: "pauseEdgeNotes" }));
  for (const id of ["note-reader", "note-editor", "note-delete-dialog"]) $(id).addEventListener("close", syncInteraction);
  $("notes-nav").addEventListener("click", () => showNotes(true));
  $("all").addEventListener("click", () => showNotes(false));
  $("categories").addEventListener("click", () => showNotes(false), true);
  $("search").addEventListener("focus", () => showNotes(false));
  for (const id of ["new-note", "notes-empty-create"]) $(id).addEventListener("click", () => openEditor(null));
  $("open-note-file").addEventListener("click", () => { if (!pending && !loadError) bridge?.postMessage({ command: "openNoteFile" }); });
  $("note-reveal-file").addEventListener("click", () => { if (editing) bridge?.postMessage({ command: "revealNoteFile", id: editing }); });
  for (const id of ["note-close", "note-cancel"]) $(id).addEventListener("click", closeEditor);
  $("note-discard").addEventListener("click", () => {
    if (windowMode) { requestWindowClose(); return; }
    if (clearEditorDraft()) $("note-editor").close();
  });
  $("note-copy-draft").addEventListener("click", () => request("copyDraft", { text: [$("note-title").value, $("note-text").value].filter(Boolean).join("\n\n") }));
  $("note-dialog-copy").addEventListener("click", () => {
    const text = $("note-text").value.trim() ? $("note-text").value : $("note-title").value;
    if (!text.trim()) { $("note-draft-status").textContent = "没有可复制的内容。"; return; }
    if (editing && !isEditorDirty()) request("copyNote", { id: editing });
    else request("copyDraft", { text });
  });
  $("note-save-copy").addEventListener("click", () => submitEditor(true));
  $("note-reader-close").addEventListener("click", () => $("note-reader").close());
  $("note-start-edit").addEventListener("click", () => enterInlineEdit());
  $("note-detach").addEventListener("click", () => {
    if (!editing || pending) return;
    // Never transfer a stale draft silently: save it first through the normal revision check.
    if (isEditorDirty()) { detachAfterSave = true; submitEditor(); }
    else { bridge?.postMessage({ command: "openNoteWindow", id: editing }); $("note-editor").close(); }
  });
  $("note-window-topmost").addEventListener("click", () => bridge?.postMessage({ command: "toggleNoteWindowTopMost" }));
  $("note-window-dock").addEventListener("click", () => requestWindowClose(true));
  $("note-reader-edit").addEventListener("click", () => {
    const note = notes.find((item) => item.Id === reading);
    if (!note || pending || loadError) return;
    $("note-reader").close(); openEditor(note);
  });
  $("note-delete-cancel").addEventListener("click", () => $("note-delete-dialog").close());
  $("note-delete-confirm").addEventListener("click", () => request("deleteNote", { id: deleting, revision: deletingRevision }));
  $("note-editor").addEventListener("cancel", (event) => { event.preventDefault(); closeEditor(); });
  $("note-delete-dialog").addEventListener("cancel", (event) => { if (pending) event.preventDefault(); });
  $("note-text").addEventListener("input", syncEditorHighlight);
  $("note-text").addEventListener("scroll", syncEditorHighlight);
  new ResizeObserver(syncEditorHighlight).observe($("note-text"));
  for (const id of ["note-title", "note-text", "note-todo"]) $(id).addEventListener("input", () => { $("note-length").textContent = `${$("note-text").value.length} / 50000`; persistEditor(); });
  $("note-form").addEventListener("submit", (event) => { event.preventDefault(); if (!$("note-editor").classList.contains("note-reading")) submitEditor(); });
  $("note-form").addEventListener("keydown", (event) => {
    if (event.ctrlKey && !event.altKey && (event.key.toLowerCase() === "s" || event.key === "Enter")) {
      event.preventDefault();
      if (!event.isComposing && event.keyCode !== 229 && !$("note-editor").classList.contains("note-reading")) submitEditor();
    }
  });
  document.querySelectorAll("[data-note-filter]").forEach((item) => item.addEventListener("click", () => { filter = item.dataset.noteFilter; render(); }));
  bridge?.addEventListener("message", (event) => {
    const data = event.data;
    if (data?.type === "noteWindowClosing") { requestWindowClose(); return; }
    if (data?.type === "noteWindowSaveAndClose") { closingAfterSave = true; submitEditor(); return; }
    if (data?.type === "noteWindowDiscardAndClose") {
      if (clearEditorDraft()) bridge?.postMessage({ command: "finishNoteWindowClose" });
      else bridge?.postMessage({ command: "cancelNoteWindowClose" });
      return;
    }
    if (["noteWindowTopMostOn", "noteWindowTopMostOff"].includes(data?.type)) {
      const on = data.type === "noteWindowTopMostOn";
      $("note-window-topmost").setAttribute("aria-pressed", String(on)); $("note-window-topmost").textContent = on ? "取消窗口置顶" : "窗口置顶"; return;
    }
    if (data?.type === "draftBackupResult") {
      if (!data.success) {
        const warning = "独立草稿备份失败，浏览器草稿仍保留；请复制重要内容。";
        $("notes-status").textContent = warning; $("note-draft-status").textContent = warning;
      }
      return;
    }
    if (["state", "notesState", "notesOpened"].includes(data?.type)) {
      if (data.noteFontSize !== undefined) applyFontSize(data.noteFontSize);
      if (edgeMode && data.type === "notesOpened") { filter = "all"; query = ""; $("notes-search").value = ""; $("scroll").scrollTop = 0; $("notes-status").textContent = ""; }
      const changed = JSON.stringify(notes) !== JSON.stringify(data.notes || []) || loadError !== (data.notesError || "");
      notes = data.notes || []; loadError = data.notesError || "";
      if (data.type === "state") {
        $("edge-notes-toggle").textContent = data.edgeNotesEnabled === false ? "已关闭" : "已开启";
        $("edge-notes-toggle").setAttribute("aria-pressed", String(data.edgeNotesEnabled !== false));
        $("edge-delay").value = String(data.edgeNotesDelay || 600);
        const dockStatus = data.edgeNotesDockStatus || "已吸附左侧 · 拖动顶部可换边";
        $("edge-dock-location").textContent = dockLabel(dockStatus, data.edgeNotesDockSide);
        $("edge-dock-location").title = dockStatus;
        if ($("note-dock-location")) { $("note-dock-location").textContent = dockLabel(dockStatus, data.edgeNotesDockSide); $("note-dock-location").title = dockStatus; }
        const screens = [{ id: "all", name: "全部屏幕" }, { id: "primary", name: "仅主屏幕" }, ...(data.notesScreens || [])];
        if (!screens.some((screen) => screen.id === data.edgeNotesScreen) && data.edgeNotesScreen) screens.push({ id: data.edgeNotesScreen, name: "已断开屏幕（请选择）" });
        const signature = JSON.stringify(screens);
        if ($("edge-screen").dataset.options !== signature) {
          $("edge-screen").replaceChildren(...screens.map((screen) => { const option = node("option", "", screen.name); option.value = screen.id; return option; }));
          $("edge-screen").dataset.options = signature;
        }
        $("edge-screen").value = data.edgeNotesScreen || "all";
        $("edge-pause").textContent = data.edgeNotesPaused ? "恢复悬停呼出" : "暂停悬停呼出";
        $("edge-pause").setAttribute("aria-pressed", String(Boolean(data.edgeNotesPaused)));
      }
      if (changed || data.type === "notesOpened") render();
      if (windowMode && !windowOpened) {
        const note = notes.find((item) => item.Id === noteWindowId);
        if (note) { windowOpened = true; openEditor(note, undefined, true); }
        else $("notes-status").textContent = "便签已删除，请关闭窗口。";
      }
      if ($("note-editor").open && editing && !pending) {
        const latest = notes.find((note) => note.Id === editing);
        if (latest?.Updated !== editingRevision) {
          if (latest && !isEditorDirty()) {
            $("note-title").value = latest.Title; $("note-text").value = latest.Text; $("note-todo").checked = latest.IsTodo;
            editingRevision = latest.Updated; editorBaseline = JSON.stringify(editorValue());
            $("note-length").textContent = `${latest.Text.length} / 50000`; refreshInlinePreview(); syncEditorHighlight();
            $("note-conflict").hidden = true;
          } else if (!latest && !isEditorDirty() && $("note-editor").classList.contains("note-reading")) {
            // A deleted clean reader must not offer editing of a stale note. Dirty drafts remain recoverable.
            $("note-editor-title").textContent = "便签已删除";
            $("note-inline-title").textContent = "便签已删除";
            $("note-inline-body").textContent = "这条便签已在其他窗口删除，请关闭此窗口。";
            $("note-start-edit").disabled = true;
          } else showConflict();
        }
      }
      if (document.body.classList.contains("show-notes")) $("view-name").textContent = "便签";
    }
    if (data?.type === "noteFileError") { $("notes-status").textContent = data.error || "无法打开该文件。"; return; }
    if (data?.type === "noteFileOpened") {
      notes = data.notes || notes; render();
      const target = notes.find((item) => item.Id === data.id);
      if (target) { if ($("note-editor").open) $("note-editor").close(); openReader(target); }
      return;
    }
    if (data?.type !== "notesResult" || data.request !== pending?.request) return;
    const operation = pending; pending = null; notes = data.notes || notes;
    const message = data.success ? ({ saveNote: "便签已保存", deleteNote: "便签已删除", toggleTodo: "待办状态已保存", togglePin: "置顶状态已保存", copyDraft: "草稿已复制到剪贴板", copyNote: "已复制到剪贴板" })[operation.command] : data.error || "操作未完成，请重试。";
    $("notes-status").textContent = message; $("note-error").textContent = data.success ? "" : message;
    if (data.success && (operation.command === "copyDraft" || operation.command === "copyNote") && $("note-editor").open) {
      $("note-draft-status").textContent = message;
    }
    if (data.success && operation.command === "saveNote") {
      if (operation.source === "quick") { $("quick-note").value = ""; persistQuick(); }
      else {
        const cleared = clearEditorDraft();
        editing = data.savedNoteId || editing;
        const saved = notes.find((note) => note.Id === editing);
        if (saved) {
          editingRevision = saved.Updated;
          // Preserve the caret and text exactly as typed; use the new revision as the baseline.
          editorBaseline = JSON.stringify(editorValue()); $("note-conflict").hidden = true;
          $("note-detach").disabled = false; $("note-reveal-file").hidden = !saved.FilePath;
          $("note-reveal-file").title = saved.FilePath ? "在文件夹中定位：" + saved.FilePath : "";
          if (cleared) $("note-draft-status").textContent = "已保存";
        }
        if (windowMode && operation.saveAsCopy) {
          bridge?.postMessage({ command: "openNoteWindow", id: editing }); bridge?.postMessage({ command: "finishNoteWindowClose" });
          closingAfterSave = false;
        }
        else if (closingAfterSave) { closingAfterSave = false; bridge?.postMessage({ command: "finishNoteWindowClose" }); }
        else if (detachAfterSave) { detachAfterSave = false; bridge?.postMessage({ command: "openNoteWindow", id: editing }); $("note-editor").close(); }
      }
    }
    if (!data.success) {
      detachAfterSave = false;
      if (closingAfterSave) { closingAfterSave = false; bridge?.postMessage({ command: "cancelNoteWindowClose" }); }
    }
    if (!data.success && operation.source === "editor" && editing && notes.find((note) => note.Id === editing)?.Updated !== editingRevision) showConflict();
    if (operation.command === "deleteNote") $("note-delete-dialog").close();
    render();
    // Do not steal focus if the user moved to another control while the request was running.
    if (operation.focus && $("note-editor").open && document.activeElement === document.body) {
      const { input, start, end, direction } = operation.focus;
      input.focus({ preventScroll: true }); input.setSelectionRange(start, end, direction);
    }
    if (data.success && operation.command === "saveNote" && operation.source === "quick") $("quick-note").focus();
  });
  // Only select note content; toolbar focus must not fall back to browser-wide selection.
  document.addEventListener("keydown", (event) => {
    if (!document.body.classList.contains("show-notes") || !event.ctrlKey || event.altKey || event.key.toLowerCase() !== "a") return;
    const active = document.activeElement;
    if (active?.matches("textarea, input:not([type=checkbox]):not([type=radio]):not([type=button]):not([type=submit])")) return;
    event.preventDefault();
    if ($("note-reader").open || ($("note-editor").open && $("note-editor").classList.contains("note-reading"))) {
      const body = $("note-reader").open ? $("note-reader-body") : $("note-inline-body"), range = document.createRange();
      body.focus(); range.selectNodeContents(body);
      const selection = window.getSelection();
      selection.removeAllRanges(); selection.addRange(range);
    } else if (!$("note-delete-dialog").open) {
      const content = $("note-editor").open ? $("note-text") : $("quick-note");
      content.focus(); content.select();
    }
  });
  // Reading mode dismisses only when both press and release happen on the outer backdrop with no selection.
  let editorBackdropDown = false;
  $("note-editor").addEventListener("pointerdown", (event) => {
    const bounds = $("note-editor").getBoundingClientRect();
    editorBackdropDown = event.target === $("note-editor") &&
      (event.clientX < bounds.left || event.clientX > bounds.right || event.clientY < bounds.top || event.clientY > bounds.bottom);
  });
  $("note-editor").addEventListener("click", (event) => {
    const wasBackdrop = editorBackdropDown;
    editorBackdropDown = false;
    if (!wasBackdrop || pending || windowMode || !$("note-editor").classList.contains("note-reading") || window.getSelection()?.toString()) return;
    closeEditor();
  });
  // Modal backdrop events target the dialog itself; clicks inside its bounds stay interactive.
  $("note-reader").addEventListener("click", (event) => {
    if (event.target !== $("note-reader") || pending) return;
    const bounds = $("note-reader").getBoundingClientRect();
    if (event.clientX >= bounds.left && event.clientX <= bounds.right && event.clientY >= bounds.top && event.clientY <= bounds.bottom) return;
    $("note-reader").close();
    if (edgeMode) bridge?.postMessage({ command: "hide" });
  });
  document.addEventListener("pointerdown", (event) => {
    const settings = $("notes-edge-settings");
    if (settings.open && !settings.contains(event.target)) settings.open = false;
  });
  document.addEventListener("keydown", (event) => {
    if (event.key === "Escape" && $("notes-edge-settings").open) {
      $("notes-edge-settings").open = false; $("notes-edge-settings").querySelector("summary").focus();
      event.preventDefault();
    }
  });
  if (windowMode) {
    document.body.classList.add("note-window", "show-notes");
    $("note-cancel").title = "关闭窗口；未保存时询问保存、放弃或取消";
    $("note-detach").hidden = true; $("note-window-topmost").hidden = false; $("note-window-dock").hidden = false;
  }
  if (edgeMode) {
    document.body.classList.add("edge-notes"); showNotes(true);
    const heading = node("div", "notes-drawer-heading"), headingRow = node("div", "notes-drawer-title-row");
    const drag = button("", "拖动便签选择吸附边", () => {}); drag.id = "note-dock-drag";
    iconButton(drag, "grip");
    drag.title = "按住拖动，松手吸附最近的上、下、左、右边缘；Esc 取消";
    headingRow.append(node("h1", "", "便签"), drag);
    const location = node("p", "", "已吸附左侧"); location.id = "note-dock-location";
    heading.append(headingRow, location); document.querySelector(".topbar").prepend(heading);
    heading.addEventListener("pointerdown", (event) => {
      if (event.button !== 0 || pending || document.querySelector("dialog[open]")) return;
      event.preventDefault(); document.activeElement?.blur(); bridge?.postMessage({ command: "move" });
    });
    document.querySelector(".notes-toolbar").append($("open-note-file"), $("new-note")); $("open-note-file").textContent = "打开"; $("new-note").textContent = "＋ 新建";
    const collapse = document.querySelector('[data-command="hide"]'); collapse.title = "收起便签"; collapse.setAttribute("aria-label", "收起便签");
    document.addEventListener("keydown", (event) => {
      if (event.key === "Escape" && !event.defaultPrevented && !$("note-reader").open && !$("note-editor").open && !$("note-delete-dialog").open && !pending) { event.preventDefault(); bridge?.postMessage({ command: "hide" }); }
    });
    const motion = matchMedia("(prefers-reduced-motion: reduce)");
    const syncMotion = () => bridge?.postMessage({ command: "notesMotion", value: String(motion.matches) });
    motion.addEventListener("change", syncMotion);
    window.addEventListener("DOMContentLoaded", () => { syncInteraction(); syncMotion(); }, { once: true });
  }
  render();
})();
