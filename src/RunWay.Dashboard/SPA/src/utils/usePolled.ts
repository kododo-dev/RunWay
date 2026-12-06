import { useCallback, useEffect, useRef, useState } from 'react';

const REFRESH_INTERVAL = 5000;

// `fetch` has to be stable between renders.
export function usePolled<T>(fetch: () => Promise<T>) {
  const [state, setState] = useState<{ data: T | null; failed: boolean }>({ data: null, failed: false });
  const last = useRef(0);

  const load = useCallback(() => {
    const call = ++last.current;
    fetch().then(
      data => { if (call === last.current) setState({ data, failed: false }); },
      () => { if (call === last.current) setState(s => ({ data: s.data, failed: true })); });
  }, [fetch]);

  useEffect(() => {
    const calls = last;
    load();
    // Not while the browser tab is in the background.
    const interval = setInterval(() => { if (!document.hidden) load(); }, REFRESH_INTERVAL);
    return () => { clearInterval(interval); calls.current++; };
  }, [load]);

  return { ...state, refresh: load };
}
