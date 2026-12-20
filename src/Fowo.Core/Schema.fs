namespace Fowo.Core

/// SQLite schema for the fowo database.
module Schema =

    [<Literal>]
    let CurrentVersion = 1

    let versionText = string CurrentVersion

    let dropTables =
        [
            "DROP TABLE IF EXISTS taxon_facts"
            "DROP TABLE IF EXISTS vernacular_names"
            "DROP TABLE IF EXISTS taxa"
            "DROP TABLE IF EXISTS dataset"
        ]

    let metaTable =
        """
        CREATE TABLE IF NOT EXISTS meta (
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL
        )
        """

    let createTables =
        [
            metaTable
            """
        CREATE TABLE IF NOT EXISTS dataset (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            title TEXT NOT NULL,
            creators TEXT NULL,
            publication_date TEXT NULL,
            rights TEXT NULL,
            source_archive TEXT NOT NULL,
            imported_at TEXT NOT NULL,
            taxa_count INTEGER NOT NULL,
            linked_synonyms_count INTEGER NOT NULL,
            common_names_count INTEGER NOT NULL,
            families_count INTEGER NOT NULL,
            extension_rows_count INTEGER NOT NULL,
            warning_count INTEGER NOT NULL
        )
        """
            """
        CREATE TABLE IF NOT EXISTS taxa (
            id INTEGER PRIMARY KEY,
            core_key TEXT NOT NULL UNIQUE,
            page_key TEXT NOT NULL UNIQUE,
            url_key TEXT NOT NULL UNIQUE,
            scientific_name TEXT NOT NULL,
            authorship TEXT NULL,
            taxon_rank TEXT NULL,
            taxon_status TEXT NULL,
            accepted_id TEXT NULL,
            accepted_literal TEXT NULL,
            kingdom TEXT NULL,
            phylum TEXT NULL,
            class_name TEXT NULL,
            taxon_order TEXT NULL,
            family TEXT NULL,
            genus TEXT NULL,
            name_folded TEXT NOT NULL,
            search_text TEXT NOT NULL
        )
        """
            """
        CREATE TABLE IF NOT EXISTS vernacular_names (
            id INTEGER PRIMARY KEY,
            taxon_id INTEGER NOT NULL REFERENCES taxa(id) ON DELETE CASCADE,
            display_name TEXT NOT NULL,
            folded_name TEXT NOT NULL,
            language TEXT NULL,
            country TEXT NULL,
            sort_order INTEGER NOT NULL
        )
        """
            """
        CREATE TABLE IF NOT EXISTS taxon_facts (
            id INTEGER PRIMARY KEY,
            taxon_id INTEGER NOT NULL REFERENCES taxa(id) ON DELETE CASCADE,
            section TEXT NOT NULL,
            row_num INTEGER NOT NULL,
            field_label TEXT NOT NULL,
            value TEXT NOT NULL
        )
        """
            "CREATE INDEX IF NOT EXISTS idx_taxa_name_folded ON taxa(name_folded, page_key)"
            "CREATE INDEX IF NOT EXISTS idx_taxa_family ON taxa(family)"
            "CREATE INDEX IF NOT EXISTS idx_taxa_accepted_id ON taxa(accepted_id)"
            "CREATE INDEX IF NOT EXISTS idx_vernacular_taxon ON vernacular_names(taxon_id, sort_order)"
            "CREATE INDEX IF NOT EXISTS idx_vernacular_folded ON vernacular_names(folded_name)"
            "CREATE INDEX IF NOT EXISTS idx_facts_taxon_section ON taxon_facts(taxon_id, section, row_num, id)"
        ]
