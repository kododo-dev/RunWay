import Box from '@mui/material/Box';
import { ListHead, ListLink, Section, columnsSx, listSx } from '@kododo-dev/way-shell';
import type { JobListItem, PendingSummary } from '../../api/api.model';
import { localDate } from '../../utils/jobUtils';
import { clock, duration, shortDate, startOfDay, timeUntil, useNow } from '../../utils/time';
import { useI18n } from '../../i18n/i18n';
import { JobName, WayLink, cardSx, mutedSx, useStateColors } from '../layout/states';

const DAY = 86400000;
const PERIOD = 5 * 60000;
const columns = 'minmax(130px, 170px) minmax(0, 1fr) 110px 120px 72px';
const typeColumns = 'minmax(0, 1fr) 90px 90px minmax(120px, 160px) minmax(120px, 160px)';

function Start({ job, now }: { job: JobListItem; now: number }) {
  const { t, lang } = useI18n();
  const { text } = useStateColors('pending');
  const at = new Date(job.scheduledAt).getTime();
  const far = at - now > DAY;
  return (
    <Box title={localDate(job.scheduledAt, lang)} sx={{ minWidth: 0 }}>
      <Box sx={{ color: text, fontWeight: 600, fontVariantNumeric: 'tabular-nums' }}>
        {far ? shortDate(job.scheduledAt, now, lang) : at <= now ? t.waitsFor(duration(now - at, t)) : timeUntil(job.scheduledAt, now, t)}
      </Box>
      {!far && <Box sx={mutedSx}>{clock(job.scheduledAt, lang, true)}</Box>}
    </Box>
  );
}

export function PendingTable({ jobs, now }: { jobs: JobListItem[]; now: number }) {
  const { t } = useI18n();
  return (
    <Box sx={listSx}>
      <ListHead columns={columns} names={[t.colStart, t.colJob, t.colPriority, t.colFailedTries, t.colNumber]} />
      {jobs.map(j => (
        <ListLink key={j.id} columns={columns} path={`jobs/${j.id}`}>
          <Start job={j} now={now} />
          <Box sx={{ minWidth: 0, display: 'flex', flexWrap: 'wrap', alignItems: 'baseline', columnGap: 1 }}>
            <JobName title={j.type.fullName}>{j.type.name}</JobName>
            {j.recurring && <Box component="span" sx={mutedSx}>{t.recurringTag}</Box>}
          </Box>
          <Box component="span" sx={j.priority === 0 ? mutedSx : undefined}>{j.priority === 0 ? '' : j.priority}</Box>
          <Box component="span">{j.retriesCount > 0 ? j.retriesCount : ''}</Box>
          <Box component="span" sx={mutedSx}>#{j.id}</Box>
        </ListLink>
      ))}
    </Box>
  );
}

export function PendingJobs({ jobs }: { jobs: JobListItem[] }) {
  const { t } = useI18n();
  // One clock for the groups and the rows, so a job whose time passes moves to the first group.
  const now = useNow();
  const today = startOfDay(now);
  // DST days are 23 or 25 hours long.
  const tomorrow = startOfDay(today + DAY * 1.1);
  const after = startOfDay(tomorrow + DAY * 1.1);
  const names = [t.groupDue, t.groupHour, t.groupToday, t.groupTomorrow, t.groupLater];
  const groups: JobListItem[][] = [[], [], [], [], []];
  for (const job of jobs) {
    const at = new Date(job.scheduledAt).getTime();
    groups[at <= now ? 0 : at < now + DAY / 24 ? 1 : at < tomorrow ? 2 : at < after ? 3 : 4].push(job);
  }
  return groups.map((g, i) => g.length > 0 && (
    <Section key={names[i]} title={names[i]} actions={i === 0 ? <Box component="span" sx={mutedSx}>{t.waitFreeServer}</Box> : undefined} flush>
      <PendingTable jobs={g} now={now} />
    </Section>
  ));
}

export function NextHour({ summary }: { summary: PendingSummary }) {
  const { t, lang } = useI18n();
  const now = useNow();
  const { mark, text } = useStateColors('pending');
  const start = new Date(summary.now).getTime();
  const counts = [summary.due, ...summary.nextHour];
  const max = Math.max(...counts, 1);
  const waited = summary.oldestDueAt ? now - new Date(summary.oldestDueAt).getTime() : 0;
  const label = (i: number) => clock(start + (i - 1) * PERIOD, lang);
  const soon = summary.nextHour.reduce((a, b) => a + b, 0);
  return (
    <Section title={t.nextHourTitle} actions={<Box component="span" sx={mutedSx}>{t.nextHourText(soon, summary.due)}</Box>}>
      <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 2.5, alignItems: 'flex-end' }}>
        <Box sx={{ minWidth: 130 }}>
          <Box sx={{ color: summary.due > 0 ? text : 'text.secondary', fontSize: '1.75rem', fontWeight: 600, lineHeight: 1.1, fontVariantNumeric: 'tabular-nums' }}>{summary.due}</Box>
          <Box sx={{ fontSize: '0.875rem', fontWeight: 500 }}>{t.dueLabel}</Box>
          <Box sx={{ ...mutedSx, minHeight: 20 }}>{summary.due > 0 ? t.longestWait(duration(Math.max(waited, 0), t)) : ''}</Box>
        </Box>
        <Box sx={{ flex: '1 1 360px', minWidth: 0 }}>
          <Box role="img" aria-label={t.nextHourChart(counts.map((c, i) => `${i === 0 ? t.dueLabel : t.periodFrom(label(i))}: ${c}`).join(', '))}
            sx={{ display: 'grid', gridTemplateColumns: 'repeat(13, minmax(0, 1fr))', gap: 0.75, alignItems: 'end', height: 92, borderBottom: 1, borderColor: 'divider' }}>
            {counts.map((c, i) => (
              <Box key={i} title={i === 0 ? `${t.dueLabel}: ${c}` : `${t.periodFrom(label(i))}: ${c}`} sx={{ display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'flex-end', gap: 0.5, height: '100%' }}>
                <Box component="span" sx={{ ...mutedSx, fontSize: '0.75rem' }}>{c > 0 ? c : ''}</Box>
                <Box sx={{
                  width: '100%', maxWidth: 40, borderRadius: '4px 4px 0 0', height: c > 0 ? `${Math.max((c / max) * 64, 4)}px` : '2px',
                  bgcolor: c === 0 ? 'divider' : mark, opacity: i === 0 || c === 0 ? 1 : 0.75,
                }} />
              </Box>
            ))}
          </Box>
          <Box aria-hidden sx={{ display: 'grid', gridTemplateColumns: 'repeat(13, minmax(0, 1fr))', gap: 0.75, pt: 0.75, fontSize: '0.75rem', color: 'text.secondary', fontVariantNumeric: 'tabular-nums' }}>
            {counts.map((_, i) => (
              <Box key={i} component="span" sx={{ textAlign: 'center', whiteSpace: 'nowrap', ...(i === 0 ? { color: text, fontWeight: 600 } : {}) }}>
                {i === 0 ? t.dueShort : i % 3 === 1 ? label(i) : ''}
              </Box>
            ))}
          </Box>
        </Box>
      </Box>
    </Section>
  );
}

export function PendingByType({ summary }: { summary: PendingSummary }) {
  const { t, lang } = useI18n();
  const now = useNow();
  const { text } = useStateColors('pending');
  const when = (date: string) => new Date(date).getTime() <= now
    ? t.waitsFor(duration(now - new Date(date).getTime(), t))
    : new Date(date).getTime() - now > DAY ? shortDate(date, now, lang) : timeUntil(date, now, t);
  return (
    <Section title={t.byType} actions={<Box component="span" sx={mutedSx}>{t.mostFirst}</Box>} flush>
      <Box sx={listSx}>
        <ListHead columns={typeColumns} names={[t.colJob, t.colWaiting, t.groupDue, t.colFirst, t.colLast]} />
        {summary.byType.map(r => (
          <Box key={r.type.fullName} sx={{ ...columnsSx(typeColumns), minHeight: 52, fontSize: '0.875rem' }}>
            <JobName title={r.type.fullName}>{r.type.name}</JobName>
            <Box component="span" sx={{ fontVariantNumeric: 'tabular-nums' }}>{r.count}</Box>
            <Box component="span" sx={{ fontVariantNumeric: 'tabular-nums', ...(r.due > 0 ? { color: text, fontWeight: 600 } : { color: 'text.secondary' }) }}>{r.due}</Box>
            <Box component="span" title={localDate(r.firstAt, lang)}>{when(r.firstAt)}</Box>
            <Box component="span" title={localDate(r.lastAt, lang)} sx={mutedSx}>{when(r.lastAt)}</Box>
          </Box>
        ))}
      </Box>
    </Section>
  );
}

export function UpNext({ summary }: { summary: PendingSummary }) {
  const { t } = useI18n();
  const now = useNow();
  const { soft, text } = useStateColors('pending');
  const waited = summary.oldestDueAt ? now - new Date(summary.oldestDueAt).getTime() : 0;
  const coming = summary.next.filter(j => new Date(j.scheduledAt).getTime() > now);
  return (
    <>
      {summary.due > 0 && (
        <WayLink path="jobs/category/pending" sx={{ display: 'flex', flexWrap: 'wrap', gap: 1, px: 2.5, py: 1.25, bgcolor: soft, borderBottom: 1, borderColor: 'divider' }}>
          <Box component="span" sx={{ color: text, fontWeight: 600, fontSize: '0.875rem' }}>{`${t.groupDue}: ${summary.due}`}</Box>
          <Box component="span" sx={{ ...mutedSx, ml: 'auto' }}>{t.longestWait(duration(Math.max(waited, 0), t))}</Box>
        </WayLink>
      )}
      {coming.map(j => (
        <WayLink key={j.id} path={`jobs/${j.id}`} sx={{ display: 'flex', alignItems: 'center', gap: 1.5, px: 2.5, py: 1.25, '&:not(:last-child)': { borderBottom: 1, borderColor: 'divider' }, '&:hover': { bgcolor: 'action.hover' } }}>
          <Box component="span" sx={{ width: 96, flexShrink: 0, color: text, fontSize: '0.875rem', fontWeight: 600, fontVariantNumeric: 'tabular-nums' }}>{timeUntil(j.scheduledAt, now, t)}</Box>
          <Box sx={{ flex: 1, minWidth: 0, display: 'flex', flexWrap: 'wrap', alignItems: 'baseline', columnGap: 1 }}>
            <JobName title={j.type.fullName}>{j.type.name}</JobName>
            {j.recurring && <Box component="span" sx={mutedSx}>{t.recurringTag}</Box>}
          </Box>
          <Box component="span" sx={mutedSx}>#{j.id}</Box>
        </WayLink>
      ))}
    </>
  );
}

export function LayoutSwitch({ byType, onChange }: { byType: boolean; onChange: (byType: boolean) => void }) {
  const { t } = useI18n();
  const { soft, text } = useStateColors('pending');
  const button = (on: boolean, label: string, value: boolean) => (
    <Box component="button" type="button" aria-pressed={on} onClick={() => onChange(value)}
      sx={{ height: 36, px: 1.75, border: 0, cursor: 'pointer', font: 'inherit', fontSize: '0.875rem', fontWeight: on ? 600 : 500, bgcolor: on ? soft : 'background.paper', color: on ? text : 'text.primary' }}>
      {label}
    </Box>
  );
  return (
    <Box role="group" aria-label={t.listLayout} sx={{ ...cardSx, display: 'inline-flex', overflow: 'hidden', borderColor: 'text.disabled', borderRadius: '8px', flexShrink: 0 }}>
      {button(!byType, t.byTime, false)}
      {button(byType, t.byType, true)}
    </Box>
  );
}
