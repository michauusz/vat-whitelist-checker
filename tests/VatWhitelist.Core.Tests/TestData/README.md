# Official test data

Published by the Polish Ministry of Finance on <https://www.gov.pl/web/kas/plik-plaski> (version of 2026-09-30), not changed here:

- `20260930.json`: a small flat file;
- `dane_testowe_2026_09_30.txt`: the pairs of NIP and account that are in it.

Texts on gov.pl are available under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/), so this licence applies to the two files, and not the MIT licence of the program.

Two things to know:

- The header says `20260907`, but the hashes were computed for `20191121`, the date of the previous version of the file. With the date from the header nothing matches.
- Three of the virtual accounts have wrong check digits, so `BankAccount.TryParse` rejects them.
