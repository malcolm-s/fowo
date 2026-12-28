namespace Fowo.Core

/// The result of a successful import.
type ImportSummary =
    {
        ArchiveName: string
        DatabasePath: string
        Taxa: int
        LinkedSynonyms: int
        CommonNames: int
        ExtensionRows: int
        WarningCount: int
        /// The first few warning messages, in import order.
        Warnings: string list
        /// UTC time, formatted as yyyy-MM-dd HH:mm:ss.
        ImportedAt: string
    }

type ImportOutcome =
    | ImportSucceeded of ImportSummary
    | ImportFailed of string

type DatasetInfo =
    {
        Title: string
        Creators: string option
        PublicationDate: string option
        Rights: string option
        SourceArchive: string
        ImportedAt: string
        TaxaCount: int
        FamiliesCount: int
        CommonNamesCount: int
    }

type TaxonListItem =
    {
        UrlKey: string
        ScientificName: string
        Authorship: string option
        Rank: string option
        Status: string option
        CommonNames: string list
    }

type BrowsePage =
    {
        Query: string
        Page: int
        TotalPages: int
        TotalCount: int
        Items: TaxonListItem list
    }

type BrowseData =
    {
        Dataset: DatasetInfo
        Results: BrowsePage
    }

type FamilyRef = { Name: string; UrlKey: string }

type FamilyListItem =
    {
        Name: string
        UrlKey: string
        TaxonCount: int
    }

type FamilyListPage =
    {
        Items: FamilyListItem list
        TotalCount: int
    }

type FamilyListData =
    {
        Dataset: DatasetInfo
        Families: FamilyListPage
    }

type GenusGroup =
    {
        Genus: string option
        Taxa: TaxonListItem list
    }

type FamilyPage =
    {
        Name: string
        UrlKey: string
        TaxonCount: int
        Genera: GenusGroup list
    }

type FamilyData =
    {
        Dataset: DatasetInfo
        Family: FamilyPage option
    }

type AcceptedNotice =
    | NoAcceptedNotice
    | AcceptedLink of name: string * urlKey: string
    | AcceptedMissing of target: string

type Fact = { Label: string; Value: string }

type FactSection =
    {
        Heading: string
        Rows: Fact list list
        TotalRows: int
    }

type CommonNameEntry =
    {
        Name: string
        Language: string option
        Country: string option
    }

type TaxonPage =
    {
        UrlKey: string
        ScientificName: string
        Authorship: string option
        Rank: string option
        Status: string option
        AcceptedNotice: AcceptedNotice
        Family: FamilyRef option
        Classification: (string * string) list
        CommonNames: CommonNameEntry list
        CommonNamesTotal: int
        DescriptionRows: Fact list list
        DescriptionTotal: int
        DistributionRows: Fact list list
        DistributionTotal: int
        ReferenceRows: Fact list list
        ReferenceTotal: int
        MediaRows: Fact list list
        MediaTotal: int
        OtherSections: FactSection list
    }

type TaxonData =
    {
        Dataset: DatasetInfo
        Taxon: TaxonPage option
    }

/// The state of the database for one page request.
type PageData<'T> =
    | NoData
    | Broken of string
    | Ready of 'T
