# vat-whitelist-checker

Checks many bank accounts at once against the Polish VAT white list ("biała lista podatników VAT"), on your own computer.

> **Work in progress.** The checking engine is ready. Downloading the list, reading CSV files and the user interface come next.

## The problem

Before paying an invoice, a Polish company should check that the seller's bank account is on the white list published by the Ministry of Finance. The official website checks one company at a time, and the official API has daily limits.

The Ministry also publishes the whole list every day as one file, made for bulk checks. It contains only hashes, so it needs a program to be useful. This is that program:

- you give it a CSV file with tax numbers (NIP) and account numbers;
- it tells you which accounts are on the list;
- the numbers never leave your computer.

## How a check works

1. The date of the list, the NIP and the account number are joined into one text.
2. The text is hashed with SHA-512, 5000 times. Every round hashes the hex text of the previous result.
3. The result is looked up in the sorted hashes of active and exempt taxpayers.
4. If it is not there, the account may be a virtual one. The digits that differ between customers are replaced with `X`, using the masks of that bank, and the search is repeated for every mask.
5. If nothing matches, the NIP alone is looked up. This finds taxpayers that have no accounts on the list.

## What the result does not tell you

- **"Not found" does not say why.** The file cannot tell a wrong account from a company that is not a VAT taxpayer.
- **There is no official confirmation.** Only the Ministry's API returns a request identifier.
- The result is valid for one day, the date of the list.
- This is not tax advice.

## Design decisions

- **Typos are caught before the lookup.** NIP and account numbers have check digits, so a mistyped number is reported as invalid and not as "missing from the list".
- **An unknown mask format stops the program.** Skipping it would silently report listed virtual accounts as missing.
- **Only 16 of 64 bytes of each hash are kept.** The index is four times smaller, and the chance of an accidental match is about 1 in 10<sup>32</sup>.

## Build and test

Requires the .NET 10 SDK.

```
dotnet test --solution VatWhitelist.slnx
```

The tests use the examples from the official specification and the [official test data](tests/VatWhitelist.Core.Tests/TestData/README.md).

## Status

- [x] Checking engine
- [ ] Downloading and indexing the daily file
- [ ] CSV input, report, command line
- [ ] Local web page
- [ ] Optional confirmation through the official API

This project is not affiliated with the Ministry of Finance.

## License

[MIT](LICENSE)
