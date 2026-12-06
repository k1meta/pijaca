import { Pipe, PipeTransform } from '@angular/core';

// Bosnian number format is 1.234,56. Browsers often ship without full bs-BA data and fall back
// to "KM 1,234.56", so use de-DE (same separators, always available) and append "KM".
const number = new Intl.NumberFormat('de-DE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

/** Formats an integer amount in fening (1 KM = 100 fening), e.g. 28990 -> "289,90 KM". */
@Pipe({ name: 'money' })
export class MoneyPipe implements PipeTransform {
  transform(fening: number): string {
    return `${number.format(fening / 100)} KM`;
  }
}
