import type { SvgIconComponent } from '@mui/icons-material';
import AutorenewIcon from '@mui/icons-material/Autorenew';
import CheckCircleIcon from '@mui/icons-material/CheckCircleOutlined';
import ErrorOutlineIcon from '@mui/icons-material/ErrorOutlineOutlined';
import HourglassEmptyIcon from '@mui/icons-material/HourglassEmpty';
import RestoreIcon from '@mui/icons-material/Restore';
import type { JobAuditItem, JobCategory, JobStatus } from '../api/api.model';

export type JobState = 'pending' | 'running' | 'retrying' | 'succeeded' | 'failed';

interface StateColors {
  /** Text and icons, also on `soft`. */
  text: string;
  /** Background. */
  soft: string;
  /** Lines and dots. */
  mark: string;
}

// RunWay's own colors: the theme has none for waiting or running.
const colors: Record<'light' | 'dark', Record<JobState, StateColors>> = {
  light: {
    pending: { text: '#5b34a8', soft: '#efe8fb', mark: '#8b5cd6' },
    running: { text: '#12469f', soft: '#e4edfc', mark: '#1d5fd1' },
    retrying: { text: '#8a3d05', soft: '#fdebdc', mark: '#c2570c' },
    succeeded: { text: '#1b5e3a', soft: '#e1f3e8', mark: '#1f8a53' },
    failed: { text: '#a61b1b', soft: '#fdecec', mark: '#c62828' },
  },
  dark: {
    pending: { text: '#cdb5ff', soft: '#352a4d', mark: '#a77bf0' },
    running: { text: '#a9ccff', soft: '#1f3357', mark: '#3f8cff' },
    retrying: { text: '#ffbe8a', soft: '#43291a', mark: '#e08a3c' },
    succeeded: { text: '#8fd3ab', soft: '#1d3a2b', mark: '#3fae74' },
    failed: { text: '#ffaaa3', soft: '#432322', mark: '#ef6b62' },
  },
};

export const stateColors = (mode: 'light' | 'dark', state: JobState) => colors[mode][state];

export const stateIcons: Record<JobState, SvgIconComponent> = {
  pending: HourglassEmptyIcon,
  running: AutorenewIcon,
  retrying: RestoreIcon,
  succeeded: CheckCircleIcon,
  failed: ErrorOutlineIcon,
};

// A waiting job that has failed before counts as retrying.
export const jobState = (job: { status: JobStatus; retriesCount: number }): JobState => {
  switch (job.status) {
    case 'Running': return 'running';
    case 'Succeeded': return 'succeeded';
    case 'Failed': return 'failed';
    default: return job.retriesCount > 0 ? 'retrying' : 'pending';
  }
};

export const categoryState = (category: JobCategory) => category.toLowerCase() as JobState;

export interface Attempt {
  number: number;
  state: 'running' | 'succeeded' | 'failed';
  startedAt?: string;
  endedAt?: string;
  runner?: string;
  error?: string;
}

// Oldest first.
export function attemptsOf(audit: JobAuditItem[], status: JobStatus): Attempt[] {
  const attempts: Attempt[] = [];
  let open: Attempt | null = null;
  for (const item of [...audit].sort((a, b) => a.time.localeCompare(b.time))) {
    if (item.type === 'Started') {
      open = { number: attempts.length + 1, state: 'running', startedAt: item.time, runner: item.details?.replace(/^#\d+ /, '') };
      attempts.push(open);
    } else if (item.type === 'Succeeded' || item.type === 'Failed') {
      if (!open) {
        open = { number: attempts.length + 1, state: 'running' };
        attempts.push(open);
      }
      open.state = item.type === 'Failed' ? 'failed' : 'succeeded';
      open.endedAt = item.time;
      if (item.type === 'Failed') open.error = item.details;
      open = null;
    }
  }
  // A try that started but never ended failed, unless it is the one running now.
  attempts.forEach((a, i) => { if (a.state === 'running' && (status !== 'Running' || i < attempts.length - 1)) a.state = 'failed'; });
  return attempts;
}

export function splitError(error: string): { type: string; message: string; full: boolean } {
  const [first, ...rest] = error.split('\n');
  const match = /^([\w.`+]+): (.*)$/.exec(first.trim());
  return { type: match?.[1] ?? '', message: match?.[2] || first.trim(), full: rest.some(l => l.trim()) };
}
