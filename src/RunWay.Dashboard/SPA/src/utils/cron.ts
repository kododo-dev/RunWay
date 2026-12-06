import type { Language } from '../i18n/translations';

const number = (text: string, max: number) => (/^\d+$/.test(text) && Number(text) <= max ? Number(text) : null);
const step = (text: string) => { const m = /^\*\/(\d+)$/.exec(text); return m && Number(m[1]) > 0 ? Number(m[1]) : null; };

const pl = (n: number, one: string, few: string, many: string) =>
  n === 1 ? `Co ${one}` : `Co ${n} ${n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 12 || n % 100 > 14) ? few : many}`;

/** A cron rule in words, or null for an uncommon one. Rules are in UTC. */
export function cronInWords(rule: string, lang: Language): string | null {
  const parts = rule.trim().split(/\s+/);
  if (parts.length !== 5) return null;
  const [minute, hour, day, month, weekday] = parts;
  const polish = lang === 'pl';
  if (month !== '*') return null;

  if (day === '*' && weekday === '*') {
    if (hour === '*') {
      const every = minute === '*' ? 1 : step(minute);
      // A step that does not divide 60 does not repeat evenly across the hour.
      if (every && 60 % every === 0) {
        if (every === 60) return polish ? 'Co godzinę' : 'Every hour';
        return polish ? pl(every, 'minutę', 'minuty', 'minut') : every === 1 ? 'Every minute' : `Every ${every} minutes`;
      }
      const at = number(minute, 59);
      if (at === 0) return polish ? 'Co godzinę' : 'Every hour';
      if (at !== null) return polish ? `Co godzinę, ${at} min po pełnej` : `Every hour, ${at} min past`;
      return null;
    }
    const hours = step(hour);
    if (minute === '0' && hours && 24 % hours === 0)
      return polish ? pl(hours, 'godzinę', 'godziny', 'godzin') : hours === 1 ? 'Every hour' : `Every ${hours} hours`;
  }

  const at = number(minute, 59);
  const hours = hour.split(',').map(h => number(h, 23));
  if (at === null || hours.some(h => h === null)) return null;
  const times = hours.map(h => `${h}:${String(at).padStart(2, '0')}`);
  const joined = times.length === 1 ? times[0] : `${times.slice(0, -1).join(', ')} ${polish ? 'i' : 'and'} ${times[times.length - 1]}`;
  const when = polish ? `o ${joined} UTC` : `at ${joined} UTC`;
  if (day === '*' && weekday === '*') return polish ? `Codziennie ${when}` : `Every day ${when}`;
  if (day === '*' && weekday === '1-5') return polish ? `Od poniedziałku do piątku ${when}` : `Monday to Friday ${when}`;
  const onDay = number(weekday, 6);
  if (day === '*' && onDay !== null) {
    const names = polish
      ? ['W niedziele', 'W poniedziałki', 'We wtorki', 'W środy', 'W czwartki', 'W piątki', 'W soboty']
      : ['On Sundays', 'On Mondays', 'On Tuesdays', 'On Wednesdays', 'On Thursdays', 'On Fridays', 'On Saturdays'];
    return `${names[onDay]} ${when}`;
  }
  const date = number(day, 31);
  if (date && weekday === '*') return polish ? `${date}. dnia miesiąca ${when}` : `On day ${date} of the month ${when}`;
  return null;
}
