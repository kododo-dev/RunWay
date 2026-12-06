import type { JobState } from './jobStates';
import type { TranslationKeys } from '../i18n/translations';

export const stateName = (state: JobState, t: TranslationKeys): string =>
    ({ pending: t.statusPending, running: t.statusRunning, retrying: t.categoryRetrying, succeeded: t.statusSucceeded, failed: t.statusFailed })[state];

// The order of the menu and the tiles.
export const jobCategories = (t: TranslationKeys) => [
    { key: 'pending',   label: t.categoryPending },
    { key: 'running',   label: t.categoryRunning },
    { key: 'retrying',  label: t.categoryRetrying },
    { key: 'succeeded', label: t.categorySucceeded },
    { key: 'failed',    label: t.categoryFailed },
] as const;

export const formatRelativeTime = (dateStr: string, t: TranslationKeys): string => {
    const diff = Math.max(0, Math.floor((Date.now() - new Date(dateStr).getTime()) / 1000));
    if (diff < 60) return t.secondsAgo(diff);
    if (diff < 3600) return t.minutesAgo(Math.floor(diff / 60));
    if (diff < 86400) return t.hoursAgo(Math.floor(diff / 3600));
    return t.daysAgo(Math.floor(diff / 86400));
};

export const localDate = (date: string, lang?: string): string => {
    if (!date) return '';
    const d = new Date(date);
    return isNaN(d.getTime()) ? date : d.toLocaleString(lang);
};
