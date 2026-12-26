(function () {
  "use strict";

  var STORE_KEY = "hemou-course-v1";
  var C = window.HEMOU_COURSE || {};
  var modules = [].concat(C.modulesPart1 || [], C.modulesPart2 || [], C.modulesPart3 || []);
  var diagrams = C.diagrams || {};
  var decisions = C.decisions || {};
  var assumptions = C.assumptions || {};
  var archMap = C.architectureMap || {};
  var meta = C.meta || { verifiedHeadSha: "8e42d08", versionRange: "v0.1.0–v1.1.2 (M0–M12 + O1 A1)", totalModules: 15, totalQuizzes: 58 };

  var state = loadState();
  var ui = {
    view: "modules",
    moduleId: modules[0] ? modules[0].id : "m00",
    decisionTarget: "",
    milestone: "All",
    query: "",
    assumptionTab: "all",
    selectedContextId: (archMap.contexts && archMap.contexts[0] && archMap.contexts[0].id) || "shared-kernel"
  };

  var $ = function (id) { return document.getElementById(id); };
  var arr = function (v) { return Array.isArray(v) ? v : (v ? [v] : []); };
  var esc = function (v) {
    return String(v == null ? "" : v).replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
  };
  var pick = function (obj, keys) {
    for (var i = 0; i < keys.length; i++) {
      if (obj && obj[keys[i]] != null && obj[keys[i]] !== "") return obj[keys[i]];
    }
    return "";
  };
  var pills = function (items) {
    return arr(items).map(function (r) { return '<span class="pill"><code>' + esc(r) + "</code></span>"; }).join("");
  };
  var fmtInline = function (v) {
    return esc(v).replace(/\*\*([^*]+)\*\*/g, "<strong>$1</strong>").replace(/`([^`]+)`/g, "<code>$1</code>");
  };

  function loadState() {
    var fallback = { completed: {}, quizAnswers: {}, theme: "light" };
    try {
      var parsed = JSON.parse(window.localStorage.getItem(STORE_KEY) || "null");
      if (!parsed) return fallback;
      return {
        completed: parsed.completed && typeof parsed.completed === "object" ? parsed.completed : {},
        quizAnswers: parsed.quizAnswers && typeof parsed.quizAnswers === "object" ? parsed.quizAnswers : {},
        theme: parsed.theme === "dark" ? "dark" : "light"
      };
    } catch (_e) { return fallback; }
  }

  function saveState() {
    try { window.localStorage.setItem(STORE_KEY, JSON.stringify(state)); } catch (_e) {}
  }

  function applyTheme() {
    document.documentElement.setAttribute("data-theme", state.theme);
    var btn = $("theme-toggle");
    if (btn) btn.textContent = state.theme === "dark" ? "\u2600 Light" : "\u25D0 Dark";
  }

  function milestoneMatches(raw, want) {
    var u = String(raw || "").toUpperCase();
    if (u === want) return true;
    var wantNum = /^M(\d+)$/.exec(want);
    if (wantNum) {
      var n = Number(wantNum[1]);
      var rng = /M(\d+)\s*[\u2013-]\s*M(\d+)/g;
      var rm;
      while ((rm = rng.exec(u)) !== null) {
        if (n >= Number(rm[1]) && n <= Number(rm[2])) return true;
      }
    }
    var tokens = u.split(/[^A-Z0-9]+/).filter(Boolean);
    return tokens.indexOf(want) !== -1;
  }

  function matchesFilter(milestoneVal, haystack) {
    if (ui.milestone !== "All") {
      var want = ui.milestone.toUpperCase();
      var ok = arr(milestoneVal).some(function (m) { return milestoneMatches(m, want); });
      if (!ok) return false;
    }
    return !ui.query || JSON.stringify(haystack || "").toLowerCase().indexOf(ui.query.toLowerCase()) !== -1;
  }

  function updateProgress() {
    var totalM = meta.totalModules || modules.length || 15;
    var totalQ = meta.totalQuizzes || modules.reduce(function (n, m) { return n + arr(m.quiz).length; }, 0) || 58;
    var doneM = modules.filter(function (m) { return !!state.completed[m.id]; }).length;
    var masteredQ = 0;
    modules.forEach(function (m) {
      arr(m.quiz).forEach(function (q) { if (state.quizAnswers[q.id] && state.quizAnswers[q.id].correct) masteredQ++; });
    });
    var pct = totalM ? Math.round((doneM / totalM) * 100) : 0;
    $("progress-modules-text").textContent = doneM + " / " + totalM + " Modules";
    $("progress-pct-text").textContent = pct + "%";
    $("progress-fill").style.width = pct + "%";
    $("progress-bar").setAttribute("aria-valuenow", String(doneM));
    $("progress-quizzes-text").textContent = masteredQ + " / " + totalQ + " Quiz Questions Mastered";
  }

  function renderSidebar() {
    var filtered = modules.filter(function (m) { return matchesFilter(m.milestone, m); });
    $("module-count-label").textContent = String(filtered.length);
    $("module-nav-list").innerHTML = filtered.length ? filtered.map(function (m) {
      var active = ui.view === "modules" && ui.moduleId === m.id ? " is-active" : "";
      var done = state.completed[m.id] ? '<span class="nav-done" title="Completed">\u2713</span>' : "";
      return '<li><button type="button" class="module-nav-btn' + active + '" data-mod="' + esc(m.id) + '">' +
        '<span class="nav-code">' + esc(m.code) + "</span><span>" + esc(m.title) + "</span>" + done + "</button></li>";
    }).join("") : '<li class="pill">No modules match current filter.</li>';
  }

  function renderModulesView() {
    var mod = modules.find(function (m) { return m.id === ui.moduleId; }) || modules[0];
    if (!mod) return '<div class="card"><p>No course modules loaded.</p></div>';
    var idx = modules.findIndex(function (m) { return m.id === mod.id; });
    var isDone = !!state.completed[mod.id];
    var note = (!matchesFilter(mod.milestone, mod) && (ui.milestone !== "All" || ui.query))
      ? '<div class="callout">This module does not match the active filter; pick a matching module in the sidebar or clear filters.</div>' : "";
    var decLinks = arr(mod.decisionIds).map(function (id) {
      return '<a class="pill pill-accent" href="#decisions/' + esc(id) + '">' + esc(id) + "</a>";
    }).join("");
    var diags = arr(mod.diagramIds).map(function (id) {
      var d = diagrams[id];
      if (!d) return "";
      var svg = typeof d === "string" ? d : d.svg;
      var cap = typeof d === "object" && d.caption ? '<p class="muted" style="margin:6px 0 0;font-size:0.86rem">' + esc(d.caption) + "</p>" : "";
      return '<div class="svg-wrap">' + svg + cap + "</div>";
    }).join("");
    var shots = arr(mod.screenshots).length ? '<section class="card"><h3>UI Screenshots</h3><div class="screenshot-grid">' +
      arr(mod.screenshots).map(function (s) {
        return '<figure class="screenshot-card"><img src="' + esc(s.src) + '" alt="' + esc(s.caption) + '" loading="lazy"><figcaption>' + esc(s.caption) + "</figcaption></figure>";
      }).join("") + "</div></section>" : "";
    var sections = arr(mod.sections).map(function (sec) {
      var refs = pills(sec.codeRefs);
      return '<section class="card"><h3>' + esc(sec.heading) + '</h3><div class="section-body">' + (sec.bodyHtml || "") + "</div>" +
        (sec.callout ? '<div class="callout">' + sec.callout + "</div>" : "") + (refs ? '<div class="ref-list">' + refs + "</div>" : "") + "</section>";
    }).join("");
    var trace = arr(mod.codeTrace).length ? '<section class="card"><h3>Verified Repository Code Trace</h3><div class="ref-list">' +
      arr(mod.codeTrace).map(function (t) { return '<span class="pill"><code>' + esc(t.path) + "</code> — " + esc(t.role) + "</span>"; }).join("") + "</div></section>" : "";
    var quiz = arr(mod.quiz).length ? '<section class="card"><h3>Module Mastery Check (' + arr(mod.quiz).length + " Questions)</h3>" +
      arr(mod.quiz).map(function (q, qi) {
        var ans = state.quizAnswers[q.id];
        var opts = arr(q.options).map(function (opt, oi) {
          var cls = "quiz-option" + (ans ? (oi === q.correctIndex ? " is-correct" : (ans.selectedIndex === oi ? " is-wrong" : "")) : "");
          return '<button type="button" class="' + cls + '" data-quiz="' + esc(q.id) + '" data-opt="' + oi + '" data-correct="' + q.correctIndex + '">' +
            String.fromCharCode(65 + oi) + ". " + esc(opt) + "</button>";
        }).join("");
        var fb = ans ? '<div class="quiz-feedback"><strong>' + (ans.correct ? "Correct!" : "Review:") + "</strong> " + esc(q.explanation) +
          (q.refPath ? ' <span class="pill"><code>' + esc(q.refPath) + "</code></span>" : "") + "</div>" : "";
        return '<div class="quiz-item"><div><strong>Q' + (qi + 1) + ".</strong> " + esc(q.question) + '</div><div class="quiz-options">' + opts + "</div>" + fb + "</div>";
      }).join("") + "</section>" : "";
    var prev = idx > 0 ? '<button type="button" class="btn-secondary" data-mod="' + esc(modules[idx - 1].id) + '">\u2190 ' + esc(modules[idx - 1].code) + "</button>" : "<span></span>";
    var next = idx < modules.length - 1 ? '<button type="button" class="btn-secondary" data-mod="' + esc(modules[idx + 1].id) + '">' + esc(modules[idx + 1].code) + " \u2192</button>" : "<span></span>";

    return note + '<article class="card"><div class="module-header"><div><div class="pill-row"><span class="pill pill-accent">' + esc(mod.code) +
      '</span><span class="pill">' + esc(mod.milestone) + '</span><span class="pill">' + esc(mod.release) + "</span></div><h2>" + esc(mod.title) +
      "</h2><p>" + esc(mod.subtitle) + '</p></div><button type="button" id="toggle-complete-btn" class="btn-primary' + (isDone ? " is-complete" : "") +
      '" data-complete-mod="' + esc(mod.id) + '">' + (isDone ? "\u2713 Module Completed" : "Mark Module Complete") + "</button></div>" +
      (arr(mod.objectives).length ? "<h3>Learning Objectives</h3><ul>" + arr(mod.objectives).map(function (o) { return "<li>" + esc(o) + "</li>"; }).join("") + "</ul>" : "") +
      (decLinks ? '<div class="ref-list"><span class="pill">Linked Decisions:</span>' + decLinks + "</div>" : "") + "</article>" +
      (diags ? '<section class="card"><h3>Architecture &amp; Flow Diagrams</h3>' + diags + "</section>" : "") +
      shots + sections + trace + quiz + '<div class="pager">' + prev + next + "</div>";
  }

  function renderDecisionCard(d) {
    var isTarget = ui.decisionTarget && ui.decisionTarget.toUpperCase() === String(d.id).toUpperCase();
    var ci = d.chosenImpact || {};
    var li = function (xs) { return arr(xs).map(function (x) { return "<li>" + esc(x) + "</li>"; }).join(""); };
    var alts = arr(d.alternatives).map(function (a) { return "<li><strong>" + esc(a.name) + ":</strong> " + esc(a.rejectedImpact) + "</li>"; }).join("");
    var refs = pills(d.codeRefs);
    return '<details class="card decision-card' + (isTarget ? " is-highlighted" : "") + '" id="dec-' + esc(d.id) + '"' + (isTarget ? " open" : "") + ">" +
      '<summary style="cursor:pointer;font-weight:700"><span class="pill pill-accent">' + esc(d.id) + '</span> <span class="pill">' + esc(d.milestone) +
      '</span> <span class="pill">' + esc(d.category) + "</span> " + esc(d.title) + "</summary>" +
      '<div style="margin-top:12px"><p><strong>Context:</strong> ' + esc(d.context) + "</p><p><strong>Decision:</strong> " + esc(d.decision) + "</p>" +
      '<div class="impact-grid"><div class="impact-box is-chosen"><h4>Chosen Impact</h4>' +
      (arr(ci.pros).length ? "<p><strong>Pros:</strong></p><ul>" + li(ci.pros) + "</ul>" : "") +
      (arr(ci.tradeoffs).length ? "<p><strong>Tradeoffs:</strong></p><ul>" + li(ci.tradeoffs) + "</ul>" : "") +
      (ci.opsCost ? "<p><strong>Ops Cost:</strong> " + esc(ci.opsCost) + "</p>" : "") +
      '</div><div class="impact-box is-rejected"><h4>Rejected Alternatives</h4><ul>' + (alts || "<li>None documented</li>") + "</ul></div></div>" +
      (d.reversibility ? '<p style="margin-top:10px"><strong>Reversibility:</strong> ' + esc(d.reversibility) + "</p>" : "") +
      (refs ? '<div class="ref-list">' + refs + "</div>" : "") + "</div></details>";
  }

  function renderDecisionsView() {
    var groups = [
      { key: "adrs", label: "Architecture Decision Records (16 ADRs)" },
      { key: "crossCutting", label: "Cross-Cutting Decisions (10)" },
      { key: "m4Remediations", label: "M4 Audit Remediations (4)" },
      { key: "m5Deviations", label: "M5 Deviations & Resolutions (6)" }
    ];
    var html = '<section class="card"><h2>Decisions, Alternatives &amp; Tradeoffs</h2>' +
      "<p>Every ADR, cross-cutting decision, M4 audit remediation, and M5 spec deviation with rejected alternatives and reversibility.</p></section>";
    var shown = 0;
    groups.forEach(function (g) {
      var items = arr(decisions[g.key]).filter(function (d) { return matchesFilter(d.milestone, d); });
      shown += items.length;
      if (items.length) {
        html += '<section class="card"><h3>' + esc(g.label) + " (" + items.length + ')</h3><div style="display:flex;flex-direction:column;gap:10px">' +
          items.map(renderDecisionCard).join("") + "</div></section>";
      }
    });
    return shown ? html : html + '<div class="card"><p>No decisions match the active milestone or search filter.</p></div>';
  }

  function renderAssumptionsView() {
    var tabs = [["all", "All Sections"], ["milestone", "Milestone & Process Assumptions"], ["gaps", "4 Known Gaps Logs"], ["audits", "14 Audit-Hardening Case Studies"]];
    var msItems = arr(assumptions.items || assumptions.milestoneAssumptions).filter(function (a) { return matchesFilter(a.milestone, a); });
    var gapItems = arr(assumptions.knownGaps).filter(function (g) { return matchesFilter(g.milestone, g); });
    var auditItems = arr(assumptions.auditLessons || assumptions.auditCaseStudies).filter(function (c) { return matchesFilter(c.milestone, c); });
    var html = '<section class="card"><h2>Assumptions, Known Gaps &amp; Audit-Hardening Lessons</h2>' +
      '<p>Repo-verified assumptions (<code>inferred</code> badge where inferred), 4 Known Gaps Logs (M1, M2, M3, M5), and 14 Audit-Hardening Case Studies.</p>' +
      '<div class="subtabs">' + tabs.map(function (t) {
        return '<button type="button" class="tab-btn' + (ui.assumptionTab === t[0] ? " is-active" : "") + '" data-asmtab="' + t[0] + '">' + t[1] + "</button>";
      }).join("") + "</div></section>";

    if (ui.assumptionTab === "all" || ui.assumptionTab === "milestone") {
      html += '<section class="card"><h3>Milestone &amp; Process Assumptions (' + msItems.length + ")</h3>" + (msItems.length ? msItems.map(function (a) {
        var badge = a.inferred === true ? ' <span class="badge-inferred">inferred</span>' : "";
        var area = pick(a, ["area", "category"]);
        var rat = pick(a, ["rationale", "context"]);
        return '<div class="quiz-item"><div class="pill-row"><span class="pill pill-accent">' + esc(a.id) + '</span><span class="pill">' +
          esc(a.milestone) + "</span>" + (area ? '<span class="pill">' + esc(area) + "</span>" : "") + badge + "</div><p><strong>" +
          esc(pick(a, ["statement", "assumption", "title"])) + "</strong></p>" + (rat ? "<p>" + esc(rat) + "</p>" : "") +
          (a.alternatives ? '<p style="font-size:0.88rem"><strong>Alternatives Considered:</strong> ' + esc(a.alternatives) + "</p>" : "") +
          '<div class="impact-grid"><div class="impact-box is-chosen"><strong>Chosen Impact:</strong> ' + esc(pick(a, ["chosenImpact", "impact"]) || "—") +
          '</div><div class="impact-box is-rejected"><strong>Alternative Impact:</strong> ' + esc(pick(a, ["alternativeImpact", "alternativesConsidered"]) || "—") +
          "</div></div>" + (a.source ? '<p style="margin-top:8px;font-size:0.84rem;color:var(--muted)">Source: <code>' + esc(a.source) + "</code></p>" : "") + "</div>";
      }).join("") : "<p>No assumptions match current filter.</p>") + "</section>";
    }
    if (ui.assumptionTab === "all" || ui.assumptionTab === "gaps") {
      html += '<section class="card"><h3>Known Gaps Logs (' + gapItems.length + ")</h3>" + (gapItems.length ? gapItems.map(function (g) {
        var sub = arr(g.items || g.gaps);
        var body = sub.length ? "<ul>" + sub.map(function (it) {
          return typeof it === "string" ? "<li>" + fmtInline(it) + "</li>" : "<li><strong>" + esc(pick(it, ["title", "id", "area"])) + ":</strong> " +
            fmtInline(pick(it, ["description", "detail", "gap", "impact"])) + (it.followUp ? " <em>(Follow-up: " + fmtInline(it.followUp) + ")</em>" : "") + "</li>";
        }).join("") + "</ul>" : "<p>" + fmtInline(pick(g, ["description", "summary", "detail", "impact"])) + "</p>";
        return '<div class="quiz-item"><div class="pill-row"><span class="pill pill-warn">' + esc(g.milestone || g.id) + "</span></div><h4>" +
          esc(g.title || ("Known Gaps — " + g.milestone)) + "</h4>" + body + (g.source ? '<p style="font-size:0.84rem;color:var(--muted)">Source: <code>' + esc(g.source) + "</code></p>" : "") + "</div>";
      }).join("") : "<p>No known gaps match current filter.</p>") + "</section>";
    }
    if (ui.assumptionTab === "all" || ui.assumptionTab === "audits") {
      html += '<section class="card"><h3>Audit-Hardening Case Studies (' + auditItems.length + ")</h3>" + (auditItems.length ? auditItems.map(function (c) {
        var risk = pick(c, ["bugOrRisk", "finding", "symptom", "issue"]);
        var broken = pick(c, ["brokenAlternativeImpact", "rootCause"]);
        var fix = pick(c, ["chosenFix", "remediation", "fix"]);
        var impact = pick(c, ["chosenFixImpact", "lesson", "verification", "impact"]);
        var refs = pills(c.evidenceRefs || c.codeRefs || c.refPath);
        return '<div class="quiz-item"><div class="pill-row"><span class="pill pill-accent">' + esc(c.id) + '</span><span class="pill">' + esc(c.milestone) +
          "</span></div><h4>" + esc(c.title) + "</h4>" + (risk ? "<p><strong>Bug / Risk:</strong> " + esc(risk) + "</p>" : "") +
          '<div class="impact-grid"><div class="impact-box is-chosen"><strong>Chosen Fix &amp; Impact:</strong> ' + esc(fix) +
          (impact ? "<br><br><em>Outcome:</em> " + esc(impact) : "") +
          '</div><div class="impact-box is-rejected"><strong>Broken Alternative Impact:</strong> ' + esc(broken || "—") + "</div></div>" +
          (refs ? '<div class="ref-list">' + refs + "</div>" : "") + "</div>";
      }).join("") : "<p>No audit case studies match current filter.</p>") + "</section>";
    }
    return html;
  }

  function renderMapView() {
    var ts = archMap.tableSummary || {};
    var contexts = arr(archMap.contexts).filter(function (c) { return matchesFilter(c.milestones, c); });
    var activeCtx = contexts.find(function (c) { return c.id === ui.selectedContextId; }) || contexts[0];
    var migrations = arr(archMap.migrations).filter(function (m) { return matchesFilter(m.milestone, m); });
    var summaryHtml = '<section class="card"><h2>Architecture &amp; PostgreSQL Schema Map</h2><div class="kpi-grid">' +
      '<div class="kpi-card"><div class="kpi-val">' + esc(ts.totalTables || 43) + "</div><div>" + esc(ts.createTables || 42) + " CREATE TABLE + " + esc(ts.journalTables || 1) + " DbUp journal = " + esc(ts.totalTables || 43) + " tables</div></div>" +
      '<div class="kpi-card"><div class="kpi-val">' + esc(ts.schemas || 9) + "</div><div>PostgreSQL Schemas</div></div>" +
      '<div class="kpi-card"><div class="kpi-val">' + arr(ts.extensions).length + "</div><div>Extensions (" + esc(arr(ts.extensions).join(", ")) + ")</div></div>" +
      '<div class="kpi-card"><div class="kpi-val">' + esc(ts.hnswIndexes || 3) + "</div><div>Partial HNSW Indexes (docs, code, api_specs)</div></div></div></section>";
    var ctxHtml = '<section class="card"><h3>Bounded-Context &amp; Governance Explorer (8 Contexts + Shared Kernel + §5.9 · ' + contexts.length + ' shown)</h3><div class="ctx-grid">' +
      contexts.map(function (c) {
        return '<button type="button" class="ctx-btn' + (activeCtx && activeCtx.id === c.id ? " is-active" : "") + '" data-ctx="' + esc(c.id) + '"><strong>' +
          esc(c.name) + "</strong><br><small>" + esc(c.kind) + " · <code>" + esc(c.schema) + "</code></small></button>";
      }).join("") + "</div>" + (activeCtx ? '<div class="quiz-item"><div class="pill-row"><span class="pill pill-accent">' + esc(activeCtx.name) +
        '</span><span class="pill">' + esc(activeCtx.kind) + '</span><span class="pill">Schema: <code>' + esc(activeCtx.schema) +
        '</code></span><span class="pill">Milestones: ' + esc(arr(activeCtx.milestones).join(", ")) + "</span></div>" +
        "<p><strong>Aggregates / Types:</strong> " + pills(activeCtx.aggregates) + "</p><p><strong>Contracts &amp; Events:</strong></p><ul>" +
        arr(activeCtx.contracts).map(function (x) { return "<li>" + esc(x) + "</li>"; }).join("") + "</ul><p><strong>Isolation Rules:</strong></p><ul>" +
        arr(activeCtx.isolationRules).map(function (x) { return "<li>" + esc(x) + "</li>"; }).join("") + '</ul><div class="ref-list">' +
        pills(activeCtx.codePaths) + "</div></div>" : "<p>No bounded contexts match current filter.</p>") + "</section>";
    var migRows = migrations.map(function (m) {
      return "<tr><td><code>" + esc(m.id) + "</code></td><td>" + esc(m.milestone) + "</td><td><code>" + esc(m.file) + "</code></td><td><code>" +
        esc(m.schema) + "</code></td><td>" + esc(m.summary) + (arr(m.tablesAdded).length ? "<br><small>Tables: " + pills(m.tablesAdded) + "</small>" : "") + "</td></tr>";
    }).join("");
    return summaryHtml + ctxHtml + '<section class="card"><h3>DbUp Migration Timeline (0001–0025, ' + migrations.length + ' shown)</h3>' +
      '<div class="section-body"><table><thead><tr><th>#</th><th>Milestone</th><th>Script</th><th>Schema</th><th>Summary &amp; Tables</th></tr></thead><tbody>' +
      (migRows || '<tr><td colspan="5">No migrations match current filter.</td></tr>') + "</tbody></table></div></section>";
  }

  function render() {
    applyTheme();
    updateProgress();
    renderSidebar();
    document.querySelectorAll(".tab-btn[data-view]").forEach(function (b) {
      var on = b.getAttribute("data-view") === ui.view;
      b.classList.toggle("is-active", on);
      b.setAttribute("aria-selected", on ? "true" : "false");
    });
    var main = $("main-content");
    if (ui.view === "decisions") main.innerHTML = renderDecisionsView();
    else if (ui.view === "assumptions") main.innerHTML = renderAssumptionsView();
    else if (ui.view === "map") main.innerHTML = renderMapView();
    else main.innerHTML = renderModulesView();
    if (ui.view === "decisions" && ui.decisionTarget) {
      var targetEl = document.getElementById("dec-" + ui.decisionTarget);
      if (targetEl) targetEl.scrollIntoView({ behavior: "smooth", block: "center" });
    }
    $("footer-sha").textContent = meta.verifiedHeadSha || "8e42d08";
    $("footer-version").textContent = meta.versionRange || "v0.1.0–v1.1.2 (M0–M12 + O1 A1)";
  }

  function syncFromHash() {
    var h = (window.location.hash || "#module/m00").replace(/^#/, "");
    if (h.indexOf("decisions/") === 0) { ui.view = "decisions"; ui.decisionTarget = decodeURIComponent(h.slice(10)); }
    else if (h === "decisions") { ui.view = "decisions"; ui.decisionTarget = ""; }
    else if (h === "assumptions") { ui.view = "assumptions"; }
    else if (h === "map") { ui.view = "map"; }
    else if (h.indexOf("module/") === 0) {
      ui.view = "modules";
      var id = h.slice(7);
      if (modules.some(function (m) { return m.id === id; })) ui.moduleId = id;
    } else { ui.view = "modules"; }
    render();
  }

  document.addEventListener("click", function (e) {
    var t = e.target;
    var tab = t.closest("[data-view]");
    if (tab) { var v = tab.getAttribute("data-view"); window.location.hash = v === "modules" ? "#module/" + ui.moduleId : "#" + v; return; }
    var modBtn = t.closest("[data-mod]");
    if (modBtn) { ui.moduleId = modBtn.getAttribute("data-mod"); window.location.hash = "#module/" + ui.moduleId; $("sidebar-nav").classList.remove("is-open"); window.scrollTo(0, 0); return; }
    var cmpBtn = t.closest("[data-complete-mod]");
    if (cmpBtn) { var mid = cmpBtn.getAttribute("data-complete-mod"); if (state.completed[mid]) delete state.completed[mid]; else state.completed[mid] = true; saveState(); render(); return; }
    var qBtn = t.closest("[data-quiz]");
    if (qBtn) { state.quizAnswers[qBtn.getAttribute("data-quiz")] = { selectedIndex: Number(qBtn.getAttribute("data-opt")), correct: Number(qBtn.getAttribute("data-opt")) === Number(qBtn.getAttribute("data-correct")) }; saveState(); render(); return; }
    var asmBtn = t.closest("[data-asmtab]");
    if (asmBtn) { ui.assumptionTab = asmBtn.getAttribute("data-asmtab"); render(); return; }
    var ctxBtn = t.closest("[data-ctx]");
    if (ctxBtn) { ui.selectedContextId = ctxBtn.getAttribute("data-ctx"); render(); }
  });

  $("milestone-filter").addEventListener("change", function (e) { ui.milestone = e.target.value; render(); });
  $("keyword-search").addEventListener("input", function (e) { ui.query = e.target.value.trim(); render(); });
  $("theme-toggle").addEventListener("click", function () { state.theme = state.theme === "dark" ? "light" : "dark"; saveState(); applyTheme(); });
  $("print-btn").addEventListener("click", function () { window.print(); });
  $("reset-progress-btn").addEventListener("click", function () { state.completed = {}; state.quizAnswers = {}; saveState(); render(); });
  $("sidebar-toggle").addEventListener("click", function () { $("sidebar-toggle").setAttribute("aria-expanded", $("sidebar-nav").classList.toggle("is-open") ? "true" : "false"); });
  window.addEventListener("hashchange", syncFromHash);
  syncFromHash();
})();
