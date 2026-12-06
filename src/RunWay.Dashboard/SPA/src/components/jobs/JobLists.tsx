import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import ReplayIcon from '@mui/icons-material/Replay';
import { EmptyState, Section, codeSx } from '@kododo-dev/way-shell';
import { useApi } from '../../api/api';
import type { JobListItem } from '../../api/api.model';
import { splitError } from '../../utils/jobStates';
import { formatRelativeTime, localDate } from '../../utils/jobUtils';
import { clock, duration, shortDate, timeUntil, useNow } from '../../utils/time';
import { useWayNavigate } from '../../utils/useWayNavigate';
import { useI18n } from '../../i18n/i18n';
import { JobName, LinkCard, Ring, StateIcon, StateTag, Tries, WayLink, cardSx, gridSx, mutedSx, useStateColors } from '../layout/states';

const rowSx = { display: 'flex', alignItems: 'center', gap: 1.5, px: 2.5, py: 1.25, '&:not(:last-child)': { borderBottom: 1, borderColor: 'divider' }, '&:hover': { bgcolor: 'action.hover' } };

export function RunningRow({ job }: { job: JobListItem }) {
  const { t, lang } = useI18n();
  const now = useNow();
  const { text } = useStateColors('running');
  return (
    <WayLink path={`jobs/${job.id}`} sx={rowSx}>
      <Ring size={24} />
      <Box sx={{ flex: 1, minWidth: 0 }}>
        <JobName title={job.type.fullName}>{job.type.name}</JobName>
        <Box component="span" sx={mutedSx}>#{job.id}, {t.since(shortDate(job.modifiedAt, now, lang))}</Box>
      </Box>
      <Box component="span" sx={{ color: text, fontSize: '0.875rem', fontWeight: 600, whiteSpace: 'nowrap', fontVariantNumeric: 'tabular-nums' }}>{duration(now - new Date(job.modifiedAt).getTime(), t)}</Box>
    </WayLink>
  );
}

// modifiedAt of a running job is when it started.
export function RunningJobs({ jobs }: { jobs: JobListItem[] }) {
  const { t, lang } = useI18n();
  const now = useNow();
  const { text } = useStateColors('running');
  return (
    <Box sx={gridSx(300)}>
      {jobs.map(j => (
        <LinkCard key={j.id} path={`jobs/${j.id}`}>
          <Box sx={{ display: 'flex', alignItems: 'center', gap: 1.5 }}>
            <Ring />
            <Box sx={{ flex: 1, minWidth: 0 }}>
              <JobName size="1rem" title={j.type.fullName}>{j.type.name}</JobName>
              <Box component="span" sx={mutedSx}>#{j.id}{j.retriesCount > 0 && `, ${t.failedTries(j.retriesCount)}`}</Box>
            </Box>
          </Box>
          <Box sx={{ display: 'flex', alignItems: 'flex-end', justifyContent: 'space-between', gap: 2 }}>
            <Box>
              <Box sx={mutedSx}>{t.runsFor}</Box>
              <Box sx={{ color: text, fontSize: '1.4375rem', fontWeight: 600, fontVariantNumeric: 'tabular-nums' }}>{duration(now - new Date(j.modifiedAt).getTime(), t)}</Box>
            </Box>
            <Box sx={{ textAlign: 'right' }}>
              <Box sx={mutedSx}>{t.startedAt}</Box>
              <Box sx={{ fontSize: '0.875rem', fontVariantNumeric: 'tabular-nums' }}>{shortDate(j.modifiedAt, now, lang)}</Box>
            </Box>
          </Box>
        </LinkCard>
      ))}
    </Box>
  );
}

export function RetryingJobs({ jobs }: { jobs: JobListItem[] }) {
  const { t, lang } = useI18n();
  const now = useNow();
  const { text } = useStateColors('retrying');
  return (
    <Box sx={gridSx(320)}>
      {jobs.map(j => {
        const running = j.status === 'Running';
        return (
          <LinkCard key={j.id} path={`jobs/${j.id}`}>
            <Box sx={{ display: 'flex', alignItems: 'center', gap: 1.5 }}>
              <StateIcon state="retrying" size={40} />
              <Box sx={{ flex: 1, minWidth: 0 }}>
                <JobName size="1rem" title={j.type.fullName}>{j.type.name}</JobName>
                <Box component="span" sx={mutedSx}>#{j.id}</Box>
              </Box>
              <StateTag state={running ? 'running' : 'pending'}>{running ? undefined : t.statusPending}</StateTag>
            </Box>
            <Box sx={{ display: 'flex', alignItems: 'center', flexWrap: 'wrap', gap: 1.25 }}>
              <Tries failed={j.retriesCount} next={running ? 'running' : 'pending'} />
              <Box component="span" sx={mutedSx}>{t.failedTries(j.retriesCount)}</Box>
            </Box>
            <Box sx={{ display: 'flex', justifyContent: 'space-between', gap: 1.5, pt: 1.75, borderTop: 1, borderColor: 'divider' }}>
              <Box component="span" sx={mutedSx}>{running ? t.tryRuns : t.nextTry}</Box>
              <Box component="span" sx={{ color: text, fontSize: '0.875rem', fontWeight: 600, fontVariantNumeric: 'tabular-nums' }}>
                {running ? t.since(shortDate(j.modifiedAt, now, lang)) : `${timeUntil(j.scheduledAt, now, t)}, ${shortDate(j.scheduledAt, now, lang)}`}
              </Box>
            </Box>
          </LinkCard>
        );
      })}
    </Box>
  );
}

export function SucceededJobs({ jobs }: { jobs: JobListItem[] }) {
  const { lang } = useI18n();
  const now = useNow(60000);
  const { mark } = useStateColors('succeeded');
  const groups = new Map<number, JobListItem[]>();
  for (const job of jobs) {
    const key = Math.floor(new Date(job.modifiedAt).getTime() / 300000) * 300000;
    groups.set(key, [...(groups.get(key) ?? []), job]);
  }
  return [...groups].map(([time, items]) => (
    <Box key={time}>
      <Box sx={{ ...mutedSx, fontWeight: 500, mb: 1 }}>{shortDate(new Date(time).toISOString(), now, lang)}</Box>
      <Box sx={{ ...cardSx, overflow: 'hidden' }}>
        {items.map(j => (
          <WayLink key={j.id} path={`jobs/${j.id}`} sx={{ ...rowSx, '&:focus-visible': { outline: '2px solid', outlineColor: 'primary.main', outlineOffset: '-2px' } }}>
            <CheckMark color={mark} />
            <Box component="span" sx={{ width: 68, flexShrink: 0, fontSize: '0.875rem', fontVariantNumeric: 'tabular-nums' }}>{clock(j.modifiedAt, lang, true)}</Box>
            <Box sx={{ flex: 1, minWidth: 0 }}><JobName title={j.type.fullName}>{j.type.name}</JobName></Box>
            <Box component="span" sx={mutedSx}>#{j.id}</Box>
          </WayLink>
        ))}
      </Box>
    </Box>
  ));
}

function CheckMark({ color }: { color: string }) {
  return (
    <Box component="svg" aria-hidden viewBox="0 0 24 24" sx={{ width: 20, height: 20, flexShrink: 0, fill: 'none', stroke: color, strokeWidth: 2, strokeLinecap: 'round', strokeLinejoin: 'round' }}>
      <circle cx="12" cy="12" r="9" /><path d="M8 12l3 3 5-6" />
    </Box>
  );
}

export function ErrorBox({ error }: { error: string }) {
  const { soft, text } = useStateColors('failed');
  const { type, message } = splitError(error);
  return (
    <Box sx={{ bgcolor: soft, borderRadius: '8px', px: 1.75, py: 1.5, overflowWrap: 'anywhere' }}>
      <Box sx={{ fontSize: '0.875rem', fontWeight: 500 }}>{message}</Box>
      {type && <Box sx={{ ...codeSx, color: text }}>{type}</Box>}
    </Box>
  );
}

export function FailedJobs({ jobs, onChange }: { jobs: JobListItem[]; onChange: () => void }) {
  const api = useApi();
  const { t, lang } = useI18n();
  const navigate = useWayNavigate();
  const now = useNow(10000);
  const [busy, setBusy] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);

  const requeue = async (id: string) => {
    setBusy(id);
    setFailed(false);
    try {
      await api.requeueJob(id);
      navigate(`jobs/${id}`);
    } catch {
      setFailed(true);
      onChange();
    } finally {
      setBusy(null);
    }
  };

  return (
    <>
      {failed && <Alert severity="error" onClose={() => setFailed(false)}>{t.requeueFailed}</Alert>}
      {jobs.map(j => (
        <Box key={j.id} sx={{ ...cardSx, p: 2.5, display: 'flex', flexDirection: 'column', gap: 1.75 }}>
          <Box sx={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 1.5 }}>
            <WayLink path={`jobs/${j.id}`} sx={{ display: 'flex', alignItems: 'center', gap: 1.5, flex: '1 1 200px', minWidth: 0, '&:hover': { textDecoration: 'underline' } }}>
              <StateIcon state="failed" size={40} />
              <Box sx={{ minWidth: 0 }}>
                <JobName size="1rem" title={j.type.fullName}>{j.type.name}</JobName>
                <Box component="span" title={localDate(j.modifiedAt, lang)} sx={mutedSx}>#{j.id}, {formatRelativeTime(j.modifiedAt, t)}</Box>
              </Box>
            </WayLink>
            <Button variant="outlined" color="inherit" startIcon={<ReplayIcon />} disabled={busy === j.id} onClick={() => requeue(j.id)}>{t.requeue}</Button>
          </Box>
          {j.error && <ErrorBox error={j.error} />}
          <Box sx={{ display: 'flex', alignItems: 'center', flexWrap: 'wrap', gap: 1.25 }}>
            <Tries failed={j.retriesCount + 1} />
            <Box component="span" sx={mutedSx}>{t.triesLast(j.retriesCount + 1, shortDate(j.modifiedAt, now, lang))}</Box>
          </Box>
        </Box>
      ))}
    </>
  );
}

export function NoJobs({ title, text }: { title: string; text: string }) {
  return <Section flush><EmptyState title={title} text={text} /></Section>;
}
