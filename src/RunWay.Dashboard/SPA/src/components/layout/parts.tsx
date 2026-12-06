import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import TablePagination from '@mui/material/TablePagination';
import Typography from '@mui/material/Typography';
import RepeatIcon from '@mui/icons-material/Repeat';
import Skeleton from '@mui/material/Skeleton';
import { alpha } from '@mui/material/styles';
import { Section, codeSx } from '@kododo-dev/way-shell';
import { useI18n } from '../../i18n/i18n';
import { cardSx, gridSx } from './states';

export function LoadFailed({ text, onRetry }: { text: string; onRetry: () => void }) {
  const { t } = useI18n();
  return <Alert severity="error" action={<Button color="inherit" size="small" onClick={onRetry}>{t.tryAgain}</Button>}>{text}</Alert>;
}

export function Payload({ data }: { data: string }) {
  const { t } = useI18n();
  let text = data;
  try { text = JSON.stringify(JSON.parse(data), null, 2); } catch { /* not JSON, shown as it is */ }
  return (
    <Section title={t.payload} actions={data && <CopyButton text={text} />}>
      {data
        ? <Box component="pre" tabIndex={0} sx={{ ...codeSx, m: 0, whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{text}</Box>
        : <Typography color="textSecondary" sx={{ fontSize: '0.875rem' }}>{t.none}</Typography>}
    </Section>
  );
}

function CopyButton({ text }: { text: string }) {
  const { t } = useI18n();
  const [copied, setCopied] = useState(false);
  // navigator.clipboard exists only on secure pages.
  if (!navigator.clipboard) return null;
  return <Button size="small" onClick={() => navigator.clipboard.writeText(text).then(() => setCopied(true), () => setCopied(false))}>{copied ? t.copied : t.copy}</Button>;
}

interface PagerProps {
  total: number;
  page: number;
  pageSize: number;
  onPage: (page: number) => void;
}

export function Pager({ total, page, pageSize, onPage }: PagerProps) {
  const { t } = useI18n();
  if (total <= pageSize) return null;
  return (
    <TablePagination
      component="div"
      count={total}
      page={page}
      onPageChange={(_, p) => onPage(p)}
      rowsPerPage={pageSize}
      rowsPerPageOptions={[pageSize]}
      labelDisplayedRows={({ from, to, count }) => `${from}-${to} ${t.of} ${count}`}
      getItemAriaLabel={type => type === 'next' ? t.nextPage : t.previousPage}
      sx={{ borderTop: 1, borderColor: 'divider' }}
    />
  );
}

// eslint-disable-next-line react-refresh/only-export-components
export const twoColumnsSx = { display: 'grid', gridTemplateColumns: { xs: 'minmax(0, 1fr)', lg: 'minmax(0, 1.7fr) minmax(0, 1fr)' }, gap: 2, alignItems: 'start' };

export function Nothing({ children }: { children: string }) {
  return <Typography color="textSecondary" sx={{ px: 2.5, py: 2, fontSize: '0.875rem' }}>{children}</Typography>;
}

export function LoadingCards() {
  const { t } = useI18n();
  return (
    <Box role="status" aria-label={t.loading} sx={gridSx(300)}>
      {[0, 1, 2].map(i => (
        <Box key={i} aria-hidden sx={{ ...cardSx, p: 2.5 }}>
          <Box sx={{ display: 'flex', alignItems: 'center', gap: 1.5, mb: 2 }}>
            <Skeleton variant="rounded" width={40} height={40} />
            <Box sx={{ flex: 1 }}><Skeleton width="60%" /><Skeleton width="30%" /></Box>
          </Box>
          <Skeleton variant="rounded" height={24} />
        </Box>
      ))}
    </Box>
  );
}

export function RecurrenceIcon({ size = 40 }: { size?: number }) {
  return (
    <Box aria-hidden sx={{ width: size, height: size, flexShrink: 0, borderRadius: '10px', color: 'primary.main', bgcolor: theme => alpha(theme.palette.primary.main, 0.12), display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
      <RepeatIcon sx={{ fontSize: size / 2 }} />
    </Box>
  );
}
