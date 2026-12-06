import { useEffect, useState } from 'react';
import type { TranslationKeys } from '../i18n/translations';

export function useNow(interval = 1000): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), interval);
    return () => clearInterval(timer);
  }, [interval]);
  return now;
}

export function duration(ms: number, t: TranslationKeys): string {
  const s = Math.max(0, Math.round(ms / 1000));
  if (s < 60) return `${s} s`;
  if (s < 3600) return `${Math.floor(s / 60)} min${s % 60 ? ` ${s % 60} s` : ''}`;
  if (s < 86400) return `${Math.floor(s / 3600)} ${t.hoursShort}${Math.floor(s / 60) % 60 ? ` ${Math.floor(s / 60) % 60} min` : ''}`;
  return t.days(Math.floor(s / 86400));
}

// "now" once the time has passed.
export function timeUntil(date: string, now: number, t: TranslationKeys): string {
  const s = Math.ceil((new Date(date).getTime() - now) / 1000);
  if (s <= 0) return t.now;
  if (s < 60) return t.in(`${s} s`);
  if (s < 3600) return t.in(`${Math.floor(s / 60)} min`);
  if (s < 86400) return t.in(`${Math.floor(s / 3600)} ${t.hoursShort}`);
  return t.in(t.days(Math.floor(s / 86400)));
}

export const startOfDay = (time: number): number => new Date(time).setHours(0, 0, 0, 0);

export const clock = (date: string | number, lang: string, seconds = false): string =>
  new Date(date).toLocaleTimeString(lang, { hour: '2-digit', minute: '2-digit', second: seconds ? '2-digit' : undefined, hourCycle: 'h23' });

// "14:30" today, "4.12, 14:30" on another day.
export function shortDate(date: string, now: number, lang: string): string {
  const time = new Date(date).getTime();
  if (startOfDay(time) === startOfDay(now)) return clock(time, lang);
  return `${new Date(time).toLocaleDateString(lang, { day: 'numeric', month: 'numeric' })}, ${clock(time, lang)}`;
}
