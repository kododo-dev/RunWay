import Box from '@mui/material/Box';
import type { JobState } from '../../utils/jobStates';
import { useStateColors } from '../layout/states';

interface SparklineProps {
  values: number[];
  state: JobState;
  height: number;
}

const WIDTH = 600;

export default function Sparkline({ values, state, height }: SparklineProps) {
  const { mark } = useStateColors(state);
  const points = values.length === 1 ? [values[0], values[0]] : values;
  const max = Math.max(1, ...points);
  const x = (i: number) => (i * WIDTH) / Math.max(1, points.length - 1);
  const y = (v: number) => height - 3 - (v / max) * (height - 8);
  const line = points.map((v, i) => `${i ? 'L' : 'M'}${x(i).toFixed(1)} ${y(v).toFixed(1)}`).join(' ');
  return (
    <Box
      component="svg"
      aria-hidden
      viewBox={`0 0 ${WIDTH} ${height}`}
      preserveAspectRatio="none"
      sx={{ display: 'block', width: '100%', height }}
    >
      {points.length > 0 && (
        <>
          <path d={`${line} L${WIDTH} ${height} L0 ${height} Z`} fill={mark} fillOpacity={0.14} />
          <path d={line} fill="none" stroke={mark} strokeWidth={2} strokeLinejoin="round" vectorEffect="non-scaling-stroke" />
        </>
      )}
    </Box>
  );
}
