# Export library licences

Report exports are made on the server: CSV by the application itself, PDF with QuestPDF and Excel with ClosedXML.
The terms below were read from the installed packages on 8 December 2026. Read them again before upgrading either
package.

## QuestPDF 2026.9.2 (PDF)

QuestPDF is not open source in the OSI sense. It is source-available and dual-licensed. The text is `LICENSE.md`
inside the package: QuestPDF Community License, version 3.0, effective 6 July 2026.

The application sets `QuestPDF.Settings.License = LicenseType.Community` in
`Main/Backend/ComplaintManagement.Infrastructure/DependencyInjection.cs`. The setting is a declaration that whoever
runs the system qualifies. The owner has stated that they do.

Free use is allowed for any one of these:

- an individual, with annual gross revenue under USD 1,000,000;
- learning and evaluation;
- a charitable or public-benefit organisation (a non-profit legal form alone is not enough);
- an academic institution that is publicly funded or non-profit, for teaching, research or its own administration;
- an open-source project under an OSI-approved licence;
- a business with annual gross revenue under USD 1,000,000, counted across entities under common control;
- someone who only uses it indirectly through another library or product.

**Not eligible, whatever their revenue:** public-sector entities and government agencies (other than academic
institutions as above) and publicly traded companies.

Other points to keep in mind:

- Eligibility is self-certified. QuestPDF may ask for written confirmation.
- When eligibility is lost there are 90 days to confirm it, buy a licence or stop using QuestPDF.
- Where the system is built or run for a client, check the licence's rules for who must be eligible. A client that is
  a government agency, a listed company or a larger business may need a paid licence.
- The package includes native components with their own licences, listed in its `ExternalDependencyLicenses` folder.
  Keep those notices with a distributed copy.

If the owner or the client does not qualify, buy a QuestPDF licence or remove PDF export before production use.

## ClosedXML 0.105.1 (Excel)

MIT licence: free to use, including commercially, with the copyright notice kept.

| Package it brings | Version | Licence |
|---|---|---|
| ClosedXML.Parser | 2.0.0 | MIT |
| DocumentFormat.OpenXml and DocumentFormat.OpenXml.Framework | 3.1.1 | MIT |
| ExcelNumberFormat | 1.1.0 | MIT |
| RBush.Signed | 4.0.0 | MIT |
| SixLabors.Fonts | 1.0.0 | Apache-2.0 |

## Used by tests only

PdfPig 0.1.16 (Apache-2.0) reads the text of exported PDFs in the backend tests. It is not part of the application.
