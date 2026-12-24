/** "Điền ô trống bằng AI" trên toàn bộ bài khớp bộ lọc: gom hết các trang, viết từng bài, lưu bộ chờ duyệt theo lô. */
export interface FillOptions<Row, Item> {
  /** Một trang kết quả của bộ lọc đang chọn (từ 1). */
  page(page: number): Promise<{ items: Row[]; totalPages: number }>;
  needs(row: Row): boolean;
  /** Viết cho một bài; null = không có gì để đề xuất. */
  fill(row: Row): Promise<Item | null>;
  /** Tạo một bộ thay đổi chờ duyệt (tối đa `batch` mục). */
  save(items: Item[]): Promise<void>;
  progress(state: FillProgress): void;
  stopped(): boolean;
  batch?: number;
}

export interface FillProgress {
  /** Số bài cần viết. */
  total: number;
  /** Số bài đã xử lý. */
  done: number;
  /** Số bài có đề xuất. */
  proposed: number;
  failed: number;
  stopped: boolean;
  /** Lỗi làm cả lượt dừng lại. */
  error?: string;
}

/** Ngần này bài lỗi liên tiếp thì gần như chắc là AI không chạy được (hết hạn mức, mất mạng): dừng. */
const GIVE_UP_AFTER = 3;

export async function fillAll<Row, Item>(o: FillOptions<Row, Item>): Promise<FillProgress> {
  const size = o.batch ?? 50;
  const state: FillProgress = { total: 0, done: 0, proposed: 0, failed: 0, stopped: false };
  // Gom danh sách trước: bộ thay đổi chưa áp dụng nên thứ tự trang không đổi trong lúc gom
  const rows: Row[] = [];
  for (let page = 1, pages = 1; page <= pages && !o.stopped(); page++) {
    const result = await o.page(page);
    pages = result.totalPages;
    rows.push(...result.items.filter((row) => o.needs(row)));
  }
  state.total = rows.length;
  o.progress({ ...state });

  let items: Item[] = [];
  let inARow = 0;
  const flush = async () => {
    if (!items.length) return;
    const batch = items;
    items = [];
    await o.save(batch);
    state.proposed += batch.length;
    o.progress({ ...state });
  };
  for (const row of rows) {
    if (o.stopped()) break;
    try {
      const item = await o.fill(row);
      inARow = 0;
      if (item !== null) items.push(item);
    } catch (error) {
      state.failed++;
      if (++inARow >= GIVE_UP_AFTER) { state.error = (error as Error).message; state.done++; break; }
    }
    state.done++;
    o.progress({ ...state });
    if (items.length >= size) await flush();
  }
  await flush();
  state.stopped = o.stopped();
  return state;
}
