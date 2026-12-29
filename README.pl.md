# Sprawdzanie kont na białej liście VAT

[English version](README.md)

Program sprawdza wiele kont naraz na białej liście podatników VAT. Dajesz mu plik CSV z NIP-ami i numerami kont, a on mówi, których kont nie ma na liście. **NIP-y i konta nie opuszczają Twojego komputera**, chyba że poprosisz ministerstwo o potwierdzenia.

![Wynik sprawdzenia ośmiu przelewów. Dane na obrazku są wymyślone.](docs/page.png)

## Jak zacząć

1. W dziale [Releases](https://github.com/michauusz/vat-whitelist-checker/releases) pobierz plik `vat-whitelist-…-win-x64.zip` i rozpakuj go. Nie wybieraj „Source code”, bo to kod programu, a nie program. Potrzebny jest 64-bitowy Windows, niczego więcej nie trzeba instalować.
2. Uruchom `vat-whitelist.exe`. Po chwili otworzy się strona w przeglądarce.
3. Wskaż plik i kliknij „Sprawdź konta”.
4. Pobierz raport. To Twoja tabela z dodatkowymi kolumnami: wynik, wyjaśnienie, sprawdzone konto i dzień listy.

Za pierwszym razem każdego dnia program pobiera listę ministerstwa, około 250 MB. Kolejne sprawdzenia tego dnia trwają chwilę.

Na koniec zamknij okno programu i kartę w przeglądarce.

### Ostrzeżenia przy uruchamianiu

Program nie jest podpisany cyfrowo, bo certyfikat kosztuje. Dlatego:

- **Windows może pokazać okno „System Windows ochronił ten komputer”.** Jeśli ufasz temu, skąd masz plik, wybierz „Więcej informacji”, a potem „Uruchom mimo to”.
- **Pierwszy start może potrwać nawet minutę**, bo antywirus sprawdza nieznany plik. Następne trwają około sekundy.
- **Antywirus może usunąć plik.** Nie wyłączaj z tego powodu ochrony. [Zgłoś to](https://github.com/michauusz/vat-whitelist-checker/issues), a jeśli znasz .NET, zbuduj program samodzielnie z kodu.

Obok archiwum jest plik `.sha256` z sumą kontrolną. Możesz ją porównać z wynikiem polecenia `Get-FileHash` w PowerShellu.

## Jaki plik

- CSV z Excela, banku albo programu księgowego. Separator i polskie znaki program rozpozna sam.
- Kolumny znajdzie po nazwach, np. „NIP” i „Numer konta”. Gdy ma wątpliwości, zapyta.
- Numery mogą mieć spacje, myślniki i `PL` na początku.

**Uwaga na Excela:** długie numery kont zamienia na zapis typu `1,02E+25` i gubi ich końcówkę. Zanim wkleisz konta, ustaw kolumnę jako tekst.

## Co znaczy wynik

| Wynik | Znaczenie |
|---|---|
| **Na liście** | Konto jest na białej liście dla tego NIP-u. |
| **Brak na liście** | Numery są poprawne, ale tej pary nie ma na liście. Lista nie mówi dlaczego: konto może być inne albo firma nie jest podatnikiem VAT. |
| **Różne odpowiedzi** | Pobrana lista i ministerstwo odpowiadają inaczej. Sprawdź to konto w wyszukiwarce ministerstwa. Pojawia się tylko przy potwierdzeniach. |
| **Błędne dane** | Brakuje numeru albo jest w nim literówka, więc nie było czego szukać. |

Gdy otworzysz raport w Excelu, konta kopiuj tylko z kolumny **„Sprawdzony numer”**. W Twojej pierwotnej kolumnie Excel może zamienić końcówki numerów na zera.
Wynik dotyczy jednego dnia.

## Potwierdzenia z ministerstwa

Zaznacz „Poproś ministerstwo o potwierdzenia”, a w raporcie znajdziesz przy każdym koncie odpowiedź ministerstwa, identyfikator zapytania i jego datę. Według [dokumentacji ministerstwa](https://www.gov.pl/web/kas/api-wykazu-podatnikow-vat) identyfikator może potwierdzać przed organami podatkowymi, że zapytanie zostało zadane. Zachowaj więc raport.

- **Program wysyła wtedy NIP-y i numery kont do ministerstwa.** Bez zaznaczenia niczego nie wysyła.
- Wysyła najwyżej 4 zapytania na sekundę i 4500 dziennie, razem z ponowionymi. Większa liczba mogłaby zablokować do północy także wyszukiwarkę ministerstwa.
- Ministerstwo liczy zapytania z całego adresu IP, a program tylko Twoje. Jeśli w firmie prosi o potwierdzenia kilka osób, razem mogą przekroczyć limit.
- Ministerstwo potwierdza tylko konta czynnych podatników VAT.
- Dokumentacja nie mówi, jak ministerstwo odpowiada na pytania o rachunki wirtualne, czyli nadawane osobno każdemu klientowi. Nie udało się tego jeszcze sprawdzić. Jeśli przy takim koncie zobaczysz „Różne odpowiedzi”, sprawdź je w wyszukiwarce i [daj znać](https://github.com/michauusz/vat-whitelist-checker/issues), bez podawania numerów.
- Możesz przerwać w każdej chwili. Otrzymane już odpowiedzi zostają w raporcie.
- Każda odpowiedź jest od razu zapisywana w pliku `potwierdzenia-RRRR-MM-DD.csv` w folderze `%LOCALAPPDATA%\vat-whitelist-checker`, więc nie przepadnie, nawet gdy zamkniesz program.

## Po co to sprawdzać

Stan na 28 grudnia 2026 r. To opis przepisów, a nie porada podatkowa.

- **Kogo to dotyczy:** transakcji między przedsiębiorcami powyżej 15 000 zł ([art. 19 Prawa przedsiębiorców](https://api.sejm.gov.pl/eli/acts/DU/2026/1484)).
- **Odpowiedzialność za VAT sprzedawcy:** gdy zapłacisz czynnemu podatnikowi VAT przelewem na konto spoza listy, możesz odpowiadać za jego zaległość w VAT od tej faktury ([art. 117ba Ordynacji podatkowej](https://api.sejm.gov.pl/eli/acts/DU/2026/622)). Liczy się lista z dnia zlecenia przelewu.
- **Jak tego uniknąć:** przy pierwszej zapłacie na takie konto złóż zawiadomienie do swojego urzędu skarbowego w ciągu 7 dni od zlecenia przelewu.
- **Koszty podatkowe, zmiana od 1 stycznia 2027 r.:** dla faktur wystawionych od tego dnia zapłata na konto spoza listy nie odbiera już prawa do kosztu. Przy fakturach wystawionych wcześniej działają stare przepisy ([Dz.U. 2026 poz. 1371](https://api.sejm.gov.pl/eli/acts/DU/2026/1371)).

Są też wyjątki, np. niektóre konta banków. W razie wątpliwości zapytaj księgowego albo doradcy podatkowego.

## Prywatność

- Program łączy się tylko z serwerem ministerstwa. Pobiera z niego całą listę, a dane z Twojego pliku wysyła tylko wtedy, gdy poprosisz o potwierdzenia.
- Strona działa tylko na Twoim komputerze, pod adresem z losowym kluczem, który zmienia się przy każdym starcie.
- W folderze `%LOCALAPPDATA%\vat-whitelist-checker` zostaje pięć ostatnich list, około 60 MB każda.
- Jeśli prosisz o potwierdzenia, zostają tam też odpowiedzi ministerstwa **z NIP-ami i numerami kont**. Program sam ich nie usuwa, bo to Twój dowód. Zanim usuniesz folder, skopiuj je.

## Dla programistów

Program działa też w konsoli: `vat-whitelist check przelewy.csv`. Opcje, budowanie i decyzje projektowe są w [angielskim README](README.md).

Program nie jest powiązany z Ministerstwem Finansów. Licencja: [MIT](LICENSE).
