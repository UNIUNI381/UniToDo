const assert = require("node:assert/strict");
const { test } = require("node:test");
const filesystem = require("node:fs");
const virtualMachine = require("node:vm");

const source = filesystem.readFileSync(require.resolve("../src/TaskManager.App/wwwroot/app.js"), "utf8");

function createDashboard() {
  // タイムラインを置き換えると横位置が0から始まるDOMと、描画待ちのフレームを再現する。
  const frames = [];
  const calendarWidget = { rangeStart: "2026-11-17T00:00:00" };
  let scrollContainer = null;
  let activeTimeEntry = null;
  const timeline = {
    set innerHTML(markup) {
      // 描画ごとに新しい横スクロール領域を返す。
      this.markup = markup;
      scrollContainer = {
        dataset: {},
        clientWidth: 480,
        scrollLeft: 0,
        addEventListener() { /* この試験ではスクロールイベントを待たずに描画を重ねる。 */ }
      };
    },
    querySelector() { /* 描画済みのスクロール領域を返す。 */ return scrollContainer; },
    querySelectorAll() { /* 締め切り等の操作接続は対象外。 */ return []; }
  };
  const context = virtualMachine.createContext({
    document: {
      addEventListener() { /* ページ全体の初期化を保留する。 */ },
      getElementById() { /* タイムラインの描画先を返す。 */ return timeline; },
      querySelector() { /* 現在のスクロール領域を返す。 */ return scrollContainer; },
      querySelectorAll() { /* 現在時刻線の位置調整を省略する。 */ return []; }
    },
    window: {
      requestAnimationFrame(callback) { /* フレームが描画されるまで実行を保留する。 */ frames.push(callback); },
      setTimeout(callback) { /* タブ切替後の待機を完了させる。 */ callback(); }
    }
  });
  virtualMachine.runInContext(source, context);
  Object.assign(context, {
    async apiRequest(path, options) {
      // 自由活動開始後のダッシュボード応答に計測中の作業ログを含める。
      if (path === "/api/v1/time-entries/start") {
        const { title } = JSON.parse(options.body);
        activeTimeEntry = { identifier: "free-entry", title, startAt: "2026-11-17T10:00:00", endAt: "2026-11-17T11:00:00" };
        calendarWidget.timeEntries = [activeTimeEntry];
      } else {
        assert.equal(path, "/api/v1/dashboard");
        return { calendarWidget, activeTimeEntry };
      }
    },
    buildDashboardRecommendationQuery() { /* 推薦の絞り込みなしで取得する。 */ return ""; },
    renderRecommendation() { /* 推薦は描画対象から外す。 */ },
    renderFollowUp() { /* 確認待ちは描画対象から外す。 */ },
    renderTimeTracker() { /* タイマー欄は描画対象から外す。 */ },
    renderTimeReviewCards() { /* 要確認ログは描画対象から外す。 */ },
    renderCalendarSummary() { /* カレンダー要約は描画対象から外す。 */ },
    renderCalendarSyncState() { /* 同期状態は描画対象から外す。 */ },
    renderCalendarEmbed() { /* 埋め込みは描画対象から外す。 */ },
    attachHorizontalDragScrolling() { /* ポインター操作の接続を省略する。 */ },
    calculateCurrentMinuteOfDay() { /* 現在時刻を正午に固定する。 */ return 720; },
    async loadPendingSystemIncident() { /* 障害情報の取得を省略する。 */ },
    async loadTasks() { /* タスク一覧の取得を省略する。 */ },
    closeFreeActivityDialog() { /* ダイアログを閉じる処理を代替する。 */ },
    showNotice(message, isError) { /* 開始処理が失敗した場合はテストを失敗させる。 */ assert.equal(isError, undefined, message); }
  });
  return {
    context, timeline,
    get scrollContainer() { /* 最新の描画先を参照する。 */ return scrollContainer; },
    flushFrames() {
      // 保留した描画処理を実行し、画面に反映された位置を確認できるようにする。
      while (frames.length) frames.shift()();
    }
  };
}

test("自由活動開始の描画と更新が同じフレームに重なっても表示中の時間帯を維持する", async () => {
  // 利用者が移動した時間帯で開始し、描画フレームを挟まず別の更新も完了させる。
  const dashboard = createDashboard();
  await dashboard.context.loadDashboard();
  dashboard.flushFrames();
  dashboard.scrollContainer.scrollLeft = 320;
  await dashboard.context.startFreeActivity({
    preventDefault() { /* テストではフォーム遷移を発生させない。 */ },
    currentTarget: { elements: { namedItem(name) {
      // 自由活動名を入力し、プロジェクトは未選択とする。
      return { value: name === "title" ? "試験用の自由活動" : "" };
    } } }
  });
  await dashboard.context.loadDashboard();
  dashboard.flushFrames();
  assert.match(dashboard.timeline.markup, /試験用の自由活動/);
  assert.equal(dashboard.scrollContainer.scrollLeft, 320);
});

test("利用者が選んだ左端は更新時に維持し、ダッシュボードへ戻ると現在時刻付近を表示する", async () => {
  // 初回表示とタブ切替では現在時刻を使い、表示中の更新では0も有効な横位置として扱う。
  const dashboard = createDashboard();
  await dashboard.context.loadDashboard();
  dashboard.flushFrames();
  assert.equal(dashboard.scrollContainer.scrollLeft, 640);

  dashboard.scrollContainer.scrollLeft = 0;
  await dashboard.context.loadDashboard();
  dashboard.flushFrames();
  assert.equal(dashboard.scrollContainer.scrollLeft, 0);

  for (const viewName of ["tasks", "dashboard"]) {
    const switching = dashboard.context.switchView(viewName);
    dashboard.flushFrames();
    await switching;
  }
  dashboard.flushFrames();
  assert.equal(dashboard.scrollContainer.scrollLeft, 640);
});
