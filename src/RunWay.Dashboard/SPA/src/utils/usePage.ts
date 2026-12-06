import { useCallback, useEffect, useRef, useState } from 'react';
import type { PagedResult } from '../api/api.model';

const REFRESH_INTERVAL = 5000;

// `fetch` has to be stable between renders; a new one starts again from the first page.
export function usePage<T>(fetch: (page: number) => Promise<PagedResult<T>>) {
  const [state, setState] = useState<{ source: unknown; page: number; data: PagedResult<T> | null; failed: boolean }>(
    { source: fetch, page: 0, data: null, failed: false });
  const current = state.source === fetch ? state : { source: fetch, page: 0, data: null, failed: false };
  const last = useRef(0);

  const load = useCallback((page: number) => {
    const call = ++last.current;
    fetch(page + 1).then(
      data => { if (call === last.current) setState({ source: fetch, page, data, failed: false }); },
      () => { if (call === last.current) setState(s => ({ source: fetch, page, data: s.source === fetch ? s.data : null, failed: true })); });
  }, [fetch]);

  useEffect(() => {
    const calls = last;
    load(0);
    return () => { calls.current++; };
  }, [load]);

  // Not while the browser tab is in the background.
  const { page } = current;
  useEffect(() => {
    const interval = setInterval(() => { if (!document.hidden) load(page); }, REFRESH_INTERVAL);
    return () => clearInterval(interval);
  }, [load, page]);

  return {
    items: current.data?.items ?? null,
    total: current.data?.totalItems ?? 0,
    pageSize: current.data?.pageSize ?? 10,
    page: current.page,
    failed: current.failed,
    setPage: load,
    refresh: () => load(current.page),
  };
}

export type Page<T> = ReturnType<typeof usePage<T>>;
