# vat-whitelist-checker

Checks many bank accounts at once against the Polish VAT white list ("biała lista podatników VAT"), on your own computer.

[Instrukcja po polsku](README.pl.md)

![The result for eight payments. The data in the picture is invented.](docs/page.png)

## The problem

A Polish company that pays an invoice above 15,000 PLN to an account outside the Ministry of Finance's white list can become liable for the seller's unpaid VAT ([details and sources, in Polish](README.pl.md#po-co-to-sprawdzać)). So the accounts have to be checked before every batch of transfers. The official website checks one company at a time, and the official API has daily limits.

The Ministry also publishes the whole list every day as one file, made for bulk checks. It contains only hashes, so it needs a program to be useful. This is that program:

- you give it a CSV file with tax numbers (NIP) and account numbers;
- it tells you which accounts are on the list;
- the numbers never leave your computer, unless you ask the Ministry for confirmations.

## Usage

Download `vat-whitelist-…-win-x64.zip` from [Releases](https://github.com/michauusz/vat-whitelist-checker/releases) (not "Source code"), unpack it and run `vat-whitelist.exe`. It is one file for 64-bit Windows and needs no installation. It is not signed, so Windows and antivirus programs may warn about it, and the first start can take up to a minute.

The messages and the report are in Polish, because the users are Polish companies.

### Page in the browser

Start the program without a command. It opens a page where you choose a file and a date, see the progress and download the report. When it cannot tell which column to check, it asks. The page works only on this computer and only until the program is closed. Close its tab too when you are done: another program could later use the same port, and an old tab would send a file to it.

### Command line

```
vat-whitelist check przelewy.csv
```

The program reads the file, downloads the list for today (once a day) and writes `przelewy-raport-2026-12-27.csv` next to it. The report is the original table with four additional columns: the result, an explanation, the account that was checked and the date of the list. It is always separated with semicolons, because this is what Polish Excel opens correctly. Copy accounts only from the column with the checked one (`Sprawdzony numer`): Excel can replace the last digits in the original column with zeros.

| Result | Meaning |
|---|---|
| `NA LIŚCIE` | The account is on the white list for this NIP. |
| `BRAK NA LIŚCIE` | Both numbers are correct, but this pair is not on the list. |
| `RÓŻNE ODPOWIEDZI` | The list and the Ministry's API disagree. Only with `--confirm`. |
| `BŁĘDNE DANE` | A number is missing or has a typo, so there was nothing to look for. |

Useful options:

| Option | Meaning |
|---|---|
| `--date 2026-12-24` | Check for another day. The Ministry keeps lists for about 30 days. |
| `--output raport.csv` | Where to write the report. If the old one is opened during the check, the new one is saved as `raport-2.csv`. |
| `--nip-column 2`, `--account-column "Rachunek odbiorcy"` | Which columns to use, by number or name, when the program cannot tell. |
| `--confirm` | Ask the Ministry's API about every account and add its answers to the report. See below. |

For scripts, the exit code is `0` when every account is listed, `2` when some payments need attention or a confirmation is missing and `1` when the file could not be checked or the report could not be saved under the chosen name.

### Confirmations from the Ministry

The downloaded list says whether an account is on it, but only the Ministry's API gives a request identifier, which according to its documentation can prove to the tax office that the question was asked. With `--confirm`, or the checkbox on the page, the program also asks the API about every correct pair and writes the answer, the identifier and the time to the report.

- **It sends the NIPs and account numbers to the Ministry.** This is why it is turned off by default.
- It sends at most four requests a second and 4500 a day, counting the repeated ones. The official limit is 5000, and going over it can block the Ministry's search page too.
- The Ministry counts requests by IP address, and the program counts them for one Windows user. When several people behind one address ask for confirmations, they can go over the limit together.
- The API confirms only accounts of active VAT taxpayers.
- The documentation does not say how the API answers about virtual accounts, and this has not been checked yet. If it says "no" about one that the list has, the result is `RÓŻNE ODPOWIEDZI`.
- When the API and the list give different answers, the result is `RÓŻNE ODPOWIEDZI`.
- Every answer is saved at once in `potwierdzenia-YYYY-MM-DD.csv` in the data folder (`%LOCALAPPDATA%\vat-whitelist-checker`), so a crash or a closed window does not lose the identifiers received so far. **This file contains the NIPs and accounts, and the program never deletes it.**
- A limit, a failure or an interruption with Ctrl+C or the button on the page leaves the rest intact: the report has the check from the list and the answers received so far.

### What files are accepted

- CSV files saved by Excel, banks and accounting programs: UTF-8, UTF-16 or Windows-1250, separated with semicolons, commas, tabs or vertical bars.
- The columns are found by their names, also when there is a title above the table. The summary shows which ones were used.
- The file can be open in Excel.
- Numbers can contain spaces, dashes and the `PL` prefix.

## How a check works

1. The date of the list, the NIP and the account number are joined into one text.
2. The text is hashed with SHA-512, 5000 times. Every round hashes the hex text of the previous result.
3. The result is looked up in the sorted hashes of active and exempt taxpayers.
4. If it is not there, the account may be a virtual one. The digits that differ between customers are replaced with `X`, using the masks of that bank, and the search is repeated for every mask.
5. If nothing matches, the NIP alone is looked up. This finds taxpayers that have no accounts on the list.

## Where the list comes from

1. The archive for the day (about 250 MB) is downloaded from the Ministry's server.
2. It is unpacked and read as a stream, so the 500 MB of JSON never has to fit in memory or on the disk.
3. The checksum published with the list and the date inside it are verified.
4. The list is saved as an index of about 60 MB, and the archive is deleted. The five newest lists are kept.

Measured on a desktop computer with a fast connection, for the list of 2026-12-24 (3.7 million entries):

| Step | Time |
|---|---|
| Download | 9 s |
| Unpack, verify, save the index | 17 s |
| Every next start on the same day | 0.1 s |

## What the result does not tell you

- **"Not found" does not say why.** The file cannot tell a wrong account from a company that is not a VAT taxpayer.
- **The list itself is not an official confirmation.** Ask for one with `--confirm`.
- The result is valid for one day, the date of the list.
- This is not tax advice.

## Design decisions

- **The program asks instead of guessing.** When a file has two columns with accounts, it stops and lists them. It looks at the numbers and not only at the names, so a column called "Odbiorca" that contains other accounts is noticed too. A payment checked against the wrong account is worse than a question.
- **Rows must not disappear.** A quotation mark that is never closed swallows the following rows of a CSV file, so it is an error with the line number. The same goes for a cell that contains the end of one row and the beginning of another.
- **Damage done by Excel is named.** Excel turns long account numbers into `1,02E+25` and loses digits. The report says so, instead of just "invalid". The checked account is written as `PL12 3456...`, because only the letters stop Excel from doing it again.
- **Typos are caught before the lookup.** NIP and account numbers have check digits, so a mistyped number is reported as invalid and not as "missing from the list".
- **An unknown mask format stops the program.** Skipping it would silently report listed virtual accounts as missing.
- **An incomplete list is never used.** A missing or empty section, an unexpected entry, a wrong checksum or a wrong date stops the program. Otherwise listed accounts would be reported as missing.
- **Confirmations are added to the check and never replace it.** The list works without limits and without sending anything. An unknown answer of the API is neither a "yes" nor a "no".
- **One place sends requests, and it guards the pace and the limit.** Every request, also a repeated one, waits for its turn and is counted right before it is sent. Counting whole files in advance looked simpler, but it lost the unused part after a failure and counted wrongly after midnight.
- **The page has a secret address.** It listens only on `127.0.0.1`, but that is not enough: other users of a shared Windows server and scripts of other websites can reach it too. Every address therefore starts with a random key that changes with every start. Without it, the answer is always "not found".
- **Payments sent to the page stay in memory.** ASP.NET Core writes larger uploads to the temporary folder by default, and this is turned off. The file is forgotten right after the check, only the ten newest reports are kept until the program ends. The only exception are the answers of the Ministry, which the user has asked for.
- **The page is plain HTML, CSS and JavaScript** built into the program. It loads nothing from the internet, and the browser is told to block everything that is not its own.
- **Two checks share one download.** The second one waits and then finds the list on the disk. A list that is already there does not wait for anything.
- **Refusals are not retried.** Server and network errors are retried twice. "Not found" and "too many requests" are final, because the answer will not change in a few seconds.
- **The index replaces the old file in one step.** It is written under a temporary name and has its own checksum, so a crash cannot leave a half-written list behind.
- **Files in use are normal.** Antivirus programs open every new file for a moment, so the program waits for a few seconds instead of throwing away a finished download.
- **Only 16 of 64 bytes of each hash are kept.** The index is four times smaller, and the chance of an accidental match is about 1 in 10<sup>32</sup>.

## Build and test

Requires the .NET 10 SDK.

```
dotnet run --project src/VatWhitelist.App
dotnet test --solution VatWhitelist.slnx
```

The tests use the examples from the official specification and the [official test data](tests/VatWhitelist.Core.Tests/TestData/README.md). They do not connect to the Ministry's server.

## Releasing

Pushing a tag like `v0.1.0` runs the tests on Windows, builds the archive with [build/package.ps1](build/package.ps1) and creates a draft on GitHub. A person checks it and publishes it. The archive contains the program, its licence and the [licences of the included libraries](THIRD-PARTY-NOTICES.txt).

## Status

- [x] Checking engine
- [x] Downloading and indexing the daily file
- [x] CSV input, report, command line
- [x] Local web page
- [x] Release for Windows
- [x] Optional confirmation through the official API

This project is not affiliated with the Ministry of Finance.

## License

[MIT](LICENSE). The official test data comes from the Ministry of Finance and has [its own licence](tests/VatWhitelist.Core.Tests/TestData/README.md).
