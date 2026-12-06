import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { useParams } from 'react-router-dom';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import ReplayIcon from '@mui/icons-material/Replay';
import { Fact, Section, codeSx } from '@kododo-dev/way-shell';
import { useApi } from '../api/api';
import type { JobDetails } from '../api/api.model';
import Page from '../components/layout/Page';
import { LoadFailed, LoadingCards, Payload, twoColumnsSx } from '../components/layout/parts';
import { StateBanner, StateIcon, mutedSx, useStateColors } from '../components/layout/states';
import { attemptsOf, jobState, splitError, type Attempt, type JobState } from '../utils/jobStates';
import { localDate } from '../utils/jobUtils';
import { duration, shortDate, timeUntil, useNow } from '../utils/time';
import { useI18n } from '../i18n/i18n';

const REFRESH_INTERVAL = 5000;
const SHOWN_ATTEMPTS = 3;

export default function JobPage() {
  const { id = '' } = useParams<{ id: string }>();
  return <Job key={id} id={id} />;
}

function Job({ id }: { id: string }) {
  const api = useApi();
  const { t, lang } = useI18n();
  const [job, setJob] = useState<JobDetails | null>(null);
  const [failed, setFailed] = useState(false);
  const [requeueing, setRequeueing] = useState(false);
  const [requeueFailed, setRequeueFailed] = useState(false);

  const load = useCallback(() =>
    api.fetchJobDetails(id).then(data => { setJob(data); setFailed(false); }, () => setFailed(true)), [api, id]);

  useEffect(() => {
    load();
    const interval = setInterval(load, REFRESH_INTERVAL);
    return () => clearInterval(interval);
  }, [load]);

  const requeue = async () => {
    setRequeueing(true);
    setRequeueFailed(false);
    try {
      await api.requeueJob(id);
      await load();
    } catch {
      setRequeueFailed(true);
    } finally {
      setRequeueing(false);
    }
  };

  const attempts = job ? attemptsOf(job.audit ?? [], job.status) : [];
  return (
    <Page title={job?.type.name ?? t.job(id)} subtitle={job && t.job(id)} onRefresh={load}>
      {failed && <LoadFailed text={t.jobFetchError} onRetry={load} />}
      {requeueFailed && <Alert severity="error" onClose={() => setRequeueFailed(false)}>{t.requeueFailed}</Alert>}
      {!job && !failed && <LoadingCards />}
      {job && (
        <>
          <Banner
            job={job}
            attempts={attempts}
            action={job.status === 'Failed' && <Button variant="contained" startIcon={<ReplayIcon />} disabled={requeueing} onClick={requeue}>{t.requeue}</Button>}
          />
          <Box sx={twoColumnsSx}>
            <Section title={t.auditTimeline}><History job={job} attempts={attempts} /></Section>
            <Stack spacing={2} sx={{ minWidth: 0 }}>
              <Section title={t.details}>
                <Box component="dl" sx={{ m: 0, display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(min(150px, 100%), 1fr))', gap: 2 }}>
                  <Fact name={t.columnId}>#{job.id}</Fact>
                  <Fact name={t.priority}>{job.priority}</Fact>
                  <Fact name={t.columnScheduledAt}>{localDate(job.scheduledAt, lang)}</Fact>
                  <Fact name={t.columnLastUpdate}>{localDate(job.modifiedAt, lang)}</Fact>
                  {job.retriesCount !== 0 && <Fact name={t.retries}>{job.retriesCount}</Fact>}
                  <Box sx={{ gridColumn: '1 / -1' }}><Fact name={t.columnType}><Box component="span" sx={codeSx}>{job.type.fullName}</Box></Fact></Box>
                </Box>
              </Section>
              <Payload data={job.data} />
            </Stack>
          </Box>
        </>
      )}
    </Page>
  );
}

function Banner({ job, attempts, action }: { job: JobDetails; attempts: Attempt[]; action: ReactNode }) {
  const { t, lang } = useI18n();
  const now = useNow();
  const state = jobState(job);
  const last = attempts[attempts.length - 1];
  const error = [...attempts].reverse().find(a => a.error)?.error;
  const lastError = error && t.lastError(splitError(error).message);
  const content: Record<JobState, [string, string | undefined]> = {
    pending: [t.bannerPending(timeUntil(job.scheduledAt, now, t)), `${t.columnScheduledAt} ${localDate(job.scheduledAt, lang)}`],
    running: [t.bannerRunning(duration(now - new Date(last?.startedAt ?? job.modifiedAt).getTime(), t)), last?.runner && t.onServer(last.runner)],
    retrying: [t.bannerRetrying(job.retriesCount + 1, timeUntil(job.scheduledAt, now, t)), lastError],
    succeeded: [t.statusSucceeded, t.bannerSucceeded(shortDate(last?.endedAt ?? job.modifiedAt, now, lang), attempts.length)],
    failed: [t.bannerFailed(attempts.length), lastError],
  };
  return <StateBanner state={state} title={content[state][0]} text={content[state][1]} action={action} />;
}

function History({ job, attempts }: { job: JobDetails; attempts: Attempt[] }) {
  const { t, lang } = useI18n();
  const [all, setAll] = useState(false);
  const newest = [...attempts].reverse();
  const shown = all ? newest : newest.slice(0, SHOWN_ATTEMPTS);
  const hidden = newest.length - shown.length;
  const created = job.audit?.find(a => a.type === 'Created');
  if (!created && attempts.length === 0 && job.status !== 'Scheduled') return <Box sx={mutedSx}>{t.noAuditRecords}</Box>;
  return (
    <Box component="ol" sx={{ m: 0, p: 0, listStyle: 'none' }}>
      {job.status === 'Scheduled' && <Step state={jobState(job)} title={attempts.length ? t.attempt(attempts.length + 1) : t.statusPending} time={t.plannedFor(localDate(job.scheduledAt, lang))} />}
      {shown.map((a, i) => <AttemptStep key={a.number} attempt={a} open={i === 0} />)}
      {hidden > 0 && <Step state="failed" title={t.earlierAttempts(hidden)}><FoldButton open={false} onClick={() => setAll(true)} text={t.showEarlier} /></Step>}
      {created && <Step state="pending" title={t.auditCreated} time={localDate(created.time, lang)} />}
    </Box>
  );
}

function AttemptStep({ attempt: a, open }: { attempt: Attempt; open: boolean }) {
  const { t, lang } = useI18n();
  const now = useNow();
  const [shown, setShown] = useState(open);
  const error = a.error ? splitError(a.error) : null;
  const took = a.startedAt && duration((a.endedAt ? new Date(a.endedAt).getTime() : now) - new Date(a.startedAt).getTime(), t);
  const start = a.startedAt ?? a.endedAt;
  const names = { running: t.attemptRunning, succeeded: t.attemptSucceeded, failed: t.attemptFailed };
  return (
    <Step
      state={a.state}
      title={t.attempt(a.number)}
      note={names[a.state]}
      time={[start && localDate(start, lang), took && (a.endedAt ? t.took(took) : a.state === 'running' ? t.lasts(took) : ''), a.runner && t.onServer(a.runner)].filter(Boolean).join(', ')}
    >
      {error && <Box sx={{ fontSize: '0.875rem', overflowWrap: 'anywhere' }}>{error.message}</Box>}
      {error?.full && <FoldButton open={shown} onClick={() => setShown(!shown)} text={shown ? t.hideError : t.showError} />}
      {error?.full && shown && (
        <Box component="pre" tabIndex={0} sx={{ ...codeSx, fontSize: '0.75rem', lineHeight: 1.55, m: 0, p: 1.5, borderRadius: '8px', bgcolor: 'action.hover', whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{a.error}</Box>
      )}
    </Step>
  );
}

function FoldButton({ open, onClick, text }: { open: boolean; onClick: () => void; text: string }) {
  return <Button size="small" aria-expanded={open} onClick={onClick} sx={{ alignSelf: 'flex-start', px: 0.75, ml: -0.75 }}>{text}</Button>;
}

function Step({ state, title, note, time, children }: { state: JobState; title: string; note?: string; time?: string; children?: ReactNode }) {
  const { text } = useStateColors(state);
  return (
    <Box component="li" sx={{ display: 'flex', gap: 1.75, '&:last-child .line': { display: 'none' }, '&:last-child .body': { pb: 0 } }}>
      <Box aria-hidden sx={{ width: 32, flexShrink: 0, display: 'flex', flexDirection: 'column', alignItems: 'center' }}>
        <StateIcon state={state} size={32} round />
        <Box className="line" sx={{ flex: 1, width: 2, my: 0.5, bgcolor: 'divider' }} />
      </Box>
      <Box className="body" sx={{ flex: 1, minWidth: 0, display: 'flex', flexDirection: 'column', gap: 0.5, pb: 2.5 }}>
        <Box sx={{ minHeight: 32, display: 'flex', alignItems: 'center', flexWrap: 'wrap', gap: 1.25, fontSize: '0.875rem' }}>
          <Box component="span" sx={{ fontWeight: 600 }}>{title}</Box>
          {note && <Box component="span" sx={{ color: text, fontSize: '0.8125rem', fontWeight: 500 }}>{note}</Box>}
        </Box>
        {time && <Box sx={mutedSx}>{time}</Box>}
        {children}
      </Box>
    </Box>
  );
}
