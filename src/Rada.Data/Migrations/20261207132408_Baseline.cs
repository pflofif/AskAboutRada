using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using NpgsqlTypes;

#nullable disable

namespace Rada.Data.Migrations
{
    /// <inheritdoc />
    public partial class Baseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,")
                .Annotation("Npgsql:PostgresExtension:vector", ",,");

            migrationBuilder.CreateTable(
                name: "agenda_questions",
                columns: table => new
                {
                    question_id = table.Column<long>(type: "bigint", nullable: false),
                    agenda_date = table.Column<DateOnly>(type: "date", nullable: false),
                    number = table.Column<string>(type: "text", nullable: true),
                    init_kind = table.Column<string>(type: "text", nullable: true),
                    title = table.Column<string>(type: "text", nullable: false),
                    family_key = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("agenda_questions_pkey", x => x.question_id);
                });

            migrationBuilder.CreateTable(
                name: "analysis_runs",
                columns: table => new
                {
                    run_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    speech_id = table.Column<string>(type: "text", nullable: false),
                    input_hash = table.Column<string>(type: "text", nullable: false),
                    text_hash = table.Column<string>(type: "text", nullable: false),
                    model = table.Column<string>(type: "text", nullable: false),
                    settings = table.Column<string>(type: "jsonb", nullable: false),
                    settings_hash = table.Column<string>(type: "text", nullable: false),
                    prompt_version = table.Column<string>(type: "text", nullable: false),
                    prompt_hash = table.Column<string>(type: "text", nullable: false),
                    run_no = table.Column<short>(type: "smallint", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    attempts = table.Column<short>(type: "smallint", nullable: false),
                    output = table.Column<string>(type: "jsonb", nullable: true),
                    raw_output = table.Column<string>(type: "text", nullable: true),
                    error = table.Column<string>(type: "text", nullable: true),
                    tokens_in = table.Column<int>(type: "integer", nullable: true),
                    tokens_out = table.Column<int>(type: "integer", nullable: true),
                    latency_ms = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("analysis_runs_pkey", x => x.run_id);
                    table.UniqueConstraint("analysis_runs_input_hash_model_settings_hash_run_no_key", x => new { x.input_hash, x.model, x.settings_hash, x.run_no });
                    table.CheckConstraint("analysis_runs_status_check", "status IN ('ok', 'invalid', 'error')");
                });

            migrationBuilder.CreateTable(
                name: "bill_pages",
                columns: table => new
                {
                    family_key = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    numbers = table.Column<string[]>(type: "text[]", nullable: false),
                    last_date = table.Column<DateOnly>(type: "date", nullable: false),
                    debates = table.Column<int>(type: "integer", nullable: false),
                    speeches = table.Column<int>(type: "integer", nullable: false),
                    pipeline_version = table.Column<string>(type: "text", nullable: false),
                    built_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    payload = table.Column<string>(type: "json", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("bill_pages_pkey", x => x.family_key);
                });

            migrationBuilder.CreateTable(
                name: "bills",
                columns: table => new
                {
                    bill_id = table.Column<int>(type: "integer", nullable: false),
                    number = table.Column<string>(type: "text", nullable: false),
                    family_key = table.Column<string>(type: "text", nullable: false),
                    role = table.Column<string>(type: "text", nullable: true),
                    type = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    registered_at = table.Column<DateOnly>(type: "date", nullable: true),
                    initiator = table.Column<string>(type: "text", nullable: true),
                    rubric = table.Column<string>(type: "text", nullable: true),
                    current_phase = table.Column<string>(type: "text", nullable: true),
                    current_phase_date = table.Column<DateOnly>(type: "date", nullable: true),
                    source_url = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("bills_pkey", x => x.bill_id);
                    table.CheckConstraint("bills_role_check", "role IN ('main', 'alternative', 'revised', 'resolution')");
                });

            migrationBuilder.CreateTable(
                name: "chron_events",
                columns: table => new
                {
                    event_date = table.Column<DateOnly>(type: "date", nullable: false),
                    ord = table.Column<int>(type: "integer", nullable: false),
                    question_id = table.Column<long>(type: "bigint", nullable: false),
                    at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    short_key = table.Column<string>(type: "text", nullable: true),
                    vote_event_id = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("chron_events_pkey", x => new { x.event_date, x.ord });
                    table.CheckConstraint("chron_events_kind_check", "kind IN ('speech', 'vote', 'registration', 'open_vote', 'other')");
                });

            migrationBuilder.CreateTable(
                name: "deputies",
                columns: table => new
                {
                    rada_id = table.Column<int>(type: "integer", nullable: false),
                    portal_id = table.Column<int>(type: "integer", nullable: true),
                    full_name = table.Column<string>(type: "text", nullable: false),
                    short_key = table.Column<string>(type: "text", nullable: false),
                    birth_date = table.Column<DateOnly>(type: "date", nullable: true),
                    photo_id = table.Column<string>(type: "text", nullable: true),
                    convocation = table.Column<short>(type: "smallint", nullable: false),
                    date_begin = table.Column<DateOnly>(type: "date", nullable: true),
                    date_end = table.Column<DateOnly>(type: "date", nullable: true),
                    profile_url = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("deputies_pkey", x => x.rada_id);
                });

            migrationBuilder.CreateTable(
                name: "ingested_files",
                columns: table => new
                {
                    source = table.Column<string>(type: "text", nullable: false),
                    path = table.Column<string>(type: "text", nullable: false),
                    sha256 = table.Column<string>(type: "text", nullable: false),
                    ingested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("ingested_files_pkey", x => new { x.source, x.path });
                });

            migrationBuilder.CreateTable(
                name: "org_relations",
                columns: table => new
                {
                    relation_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    relation = table.Column<string>(type: "text", nullable: false),
                    mutual = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]"),
                    active = table.Column<string>(type: "text", nullable: true),
                    passive = table.Column<string>(type: "text", nullable: true),
                    from_date = table.Column<DateOnly>(type: "date", nullable: true),
                    to_date = table.Column<DateOnly>(type: "date", nullable: true),
                    term = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("org_relations_pkey", x => x.relation_id);
                });

            migrationBuilder.CreateTable(
                name: "orgs",
                columns: table => new
                {
                    org_id = table.Column<string>(type: "text", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    acronym = table.Column<string>(type: "text", nullable: true),
                    from_date = table.Column<DateOnly>(type: "date", nullable: true),
                    to_date = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("orgs_pkey", x => x.org_id);
                });

            migrationBuilder.CreateTable(
                name: "persons",
                columns: table => new
                {
                    person_id = table.Column<string>(type: "text", nullable: false),
                    full_name = table.Column<string>(type: "text", nullable: false),
                    surname = table.Column<string>(type: "text", nullable: false),
                    forename = table.Column<string>(type: "text", nullable: false),
                    patronymic = table.Column<string>(type: "text", nullable: true),
                    short_key = table.Column<string>(type: "text", nullable: false),
                    birth_date = table.Column<DateOnly>(type: "date", nullable: true),
                    sex = table.Column<string>(type: "text", nullable: true),
                    photo_urls = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]"),
                    birth_year = table.Column<short>(type: "smallint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("persons_pkey", x => x.person_id);
                });

            migrationBuilder.CreateTable(
                name: "pipeline_runs",
                columns: table => new
                {
                    run_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    stage = table.Column<string>(type: "text", nullable: false),
                    pipeline_version = table.Column<string>(type: "text", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false, defaultValueSql: "'running'"),
                    stats = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'{}'")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pipeline_runs_pkey", x => x.run_id);
                    table.CheckConstraint("pipeline_runs_status_check", "status IN ('running', 'succeeded', 'failed')");
                });

            migrationBuilder.CreateTable(
                name: "rada_factions",
                columns: table => new
                {
                    code = table.Column<short>(type: "smallint", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("rada_factions_pkey", x => x.code);
                    table.CheckConstraint("rada_factions_kind_check", "kind IN ('faction', 'group', 'none')");
                });

            migrationBuilder.CreateTable(
                name: "source_snapshots",
                columns: table => new
                {
                    snapshot_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    source = table.Column<string>(type: "text", nullable: false),
                    version = table.Column<string>(type: "text", nullable: false),
                    fetched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    manifest = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("source_snapshots_pkey", x => x.snapshot_id);
                    table.UniqueConstraint("source_snapshots_source_version_key", x => new { x.source, x.version });
                    table.CheckConstraint("source_snapshots_source_check", "source IN ('parlamint', 'rada')");
                });

            migrationBuilder.CreateTable(
                name: "speech_analysis_pages",
                columns: table => new
                {
                    speech_id = table.Column<string>(type: "text", nullable: false),
                    payload = table.Column<string>(type: "json", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("speech_analysis_pages_pkey", x => x.speech_id);
                });

            migrationBuilder.CreateTable(
                name: "debates",
                columns: table => new
                {
                    question_id = table.Column<long>(type: "bigint", nullable: false),
                    debate_date = table.Column<DateOnly>(type: "date", nullable: false),
                    family_key = table.Column<string>(type: "text", nullable: true),
                    number = table.Column<string>(type: "text", nullable: true),
                    stage = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("debates_pkey", x => new { x.question_id, x.debate_date });
                    table.ForeignKey(
                        name: "debates_question_id_fkey",
                        column: x => x.question_id,
                        principalTable: "agenda_questions",
                        principalColumn: "question_id");
                });

            migrationBuilder.CreateTable(
                name: "arguments",
                columns: table => new
                {
                    run_id = table.Column<long>(type: "bigint", nullable: false),
                    ord = table.Column<short>(type: "smallint", nullable: false),
                    speech_id = table.Column<string>(type: "text", nullable: false),
                    claim = table.Column<string>(type: "text", nullable: false),
                    polarity = table.Column<string>(type: "text", nullable: false),
                    paragraph = table.Column<string>(type: "text", nullable: false),
                    quote_model = table.Column<string>(type: "text", nullable: false),
                    segment_id = table.Column<string>(type: "text", nullable: true),
                    quote = table.Column<string>(type: "text", nullable: true),
                    char_start = table.Column<int>(type: "integer", nullable: true),
                    char_end = table.Column<int>(type: "integer", nullable: true),
                    verification = table.Column<string>(type: "text", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    similarity = table.Column<float>(type: "real", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("arguments_pkey", x => new { x.run_id, x.ord });
                    table.CheckConstraint("arguments_polarity_check", "polarity IN ('pro', 'con', 'neutral')");
                    table.CheckConstraint("arguments_verification_check", "verification IN ('exact', 'snapped', 'rejected')");
                    table.ForeignKey(
                        name: "arguments_run_id_fkey",
                        column: x => x.run_id,
                        principalTable: "analysis_runs",
                        principalColumn: "run_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stances",
                columns: table => new
                {
                    speech_id = table.Column<string>(type: "text", nullable: false),
                    model = table.Column<string>(type: "text", nullable: false),
                    prompt_hash = table.Column<string>(type: "text", nullable: false),
                    settings_hash = table.Column<string>(type: "text", nullable: false),
                    input_hash = table.Column<string>(type: "text", nullable: false),
                    label = table.Column<string>(type: "text", nullable: false),
                    target = table.Column<string>(type: "text", nullable: false),
                    agreement_runs = table.Column<short>(type: "smallint", nullable: false),
                    total_runs = table.Column<short>(type: "smallint", nullable: false),
                    rationale = table.Column<string>(type: "text", nullable: false),
                    run_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("stances_pkey", x => new { x.speech_id, x.model, x.prompt_hash, x.settings_hash });
                    table.CheckConstraint("stances_label_check", "label IN ('pro', 'con', 'conditional', 'neutral', 'unclear')");
                    table.CheckConstraint("stances_target_check", "target IN ('bill', 'procedure', 'other_bill')");
                    table.ForeignKey(
                        name: "stances_run_id_fkey",
                        column: x => x.run_id,
                        principalTable: "analysis_runs",
                        principalColumn: "run_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "bill_passings",
                columns: table => new
                {
                    bill_id = table.Column<int>(type: "integer", nullable: false),
                    ord = table.Column<short>(type: "smallint", nullable: false),
                    passed_on = table.Column<DateOnly>(type: "date", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("bill_passings_pkey", x => new { x.bill_id, x.ord });
                    table.ForeignKey(
                        name: "bill_passings_bill_id_fkey",
                        column: x => x.bill_id,
                        principalTable: "bills",
                        principalColumn: "bill_id");
                });

            migrationBuilder.CreateTable(
                name: "question_reporters",
                columns: table => new
                {
                    question_id = table.Column<long>(type: "bigint", nullable: false),
                    ord = table.Column<short>(type: "smallint", nullable: false),
                    kind = table.Column<char>(type: "character(1)", nullable: false),
                    position = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: false),
                    rada_id = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("question_reporters_pkey", x => new { x.question_id, x.ord });
                    table.CheckConstraint("question_reporters_kind_check", "kind IN ('D', 'S')");
                    table.ForeignKey(
                        name: "question_reporters_question_id_fkey",
                        column: x => x.question_id,
                        principalTable: "agenda_questions",
                        principalColumn: "question_id");
                    table.ForeignKey(
                        name: "question_reporters_rada_id_fkey",
                        column: x => x.rada_id,
                        principalTable: "deputies",
                        principalColumn: "rada_id");
                });

            migrationBuilder.CreateTable(
                name: "affiliations",
                columns: table => new
                {
                    affiliation_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    person_id = table.Column<string>(type: "text", nullable: false),
                    org_id = table.Column<string>(type: "text", nullable: false),
                    role = table.Column<string>(type: "text", nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: true),
                    to_date = table.Column<DateOnly>(type: "date", nullable: true),
                    term = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("affiliations_pkey", x => x.affiliation_id);
                    table.ForeignKey(
                        name: "affiliations_org_id_fkey",
                        column: x => x.org_id,
                        principalTable: "orgs",
                        principalColumn: "org_id");
                    table.ForeignKey(
                        name: "affiliations_person_id_fkey",
                        column: x => x.person_id,
                        principalTable: "persons",
                        principalColumn: "person_id");
                });

            migrationBuilder.CreateTable(
                name: "deputy_pages",
                columns: table => new
                {
                    rada_id = table.Column<int>(type: "integer", nullable: false),
                    rada_ids = table.Column<int[]>(type: "integer[]", nullable: false),
                    person_id = table.Column<string>(type: "text", nullable: true),
                    full_name = table.Column<string>(type: "text", nullable: false),
                    names = table.Column<string>(type: "text", nullable: false),
                    speeches = table.Column<int>(type: "integer", nullable: false),
                    pipeline_version = table.Column<string>(type: "text", nullable: false),
                    built_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    payload = table.Column<string>(type: "json", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("deputy_pages_pkey", x => x.rada_id);
                    table.ForeignKey(
                        name: "deputy_pages_person_id_fkey",
                        column: x => x.person_id,
                        principalTable: "persons",
                        principalColumn: "person_id");
                    table.ForeignKey(
                        name: "deputy_pages_rada_id_fkey",
                        column: x => x.rada_id,
                        principalTable: "deputies",
                        principalColumn: "rada_id");
                });

            migrationBuilder.CreateTable(
                name: "person_links",
                columns: table => new
                {
                    person_id = table.Column<string>(type: "text", nullable: false),
                    rada_id = table.Column<int>(type: "integer", nullable: false),
                    method = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("person_links_pkey", x => new { x.person_id, x.rada_id });
                    table.UniqueConstraint("person_links_rada_id_key", x => x.rada_id);
                    table.CheckConstraint("person_links_method_check", "method IN ('photo+name_birth', 'photo', 'name_birth', 'manual')");
                    table.ForeignKey(
                        name: "person_links_person_id_fkey",
                        column: x => x.person_id,
                        principalTable: "persons",
                        principalColumn: "person_id");
                    table.ForeignKey(
                        name: "person_links_rada_id_fkey",
                        column: x => x.rada_id,
                        principalTable: "deputies",
                        principalColumn: "rada_id");
                });

            migrationBuilder.CreateTable(
                name: "person_names",
                columns: table => new
                {
                    person_id = table.Column<string>(type: "text", nullable: false),
                    ord = table.Column<short>(type: "smallint", nullable: false),
                    surname = table.Column<string>(type: "text", nullable: false),
                    forename = table.Column<string>(type: "text", nullable: false),
                    patronymic = table.Column<string>(type: "text", nullable: true),
                    short_key = table.Column<string>(type: "text", nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: true),
                    to_date = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("person_names_pkey", x => new { x.person_id, x.ord });
                    table.ForeignKey(
                        name: "person_names_person_id_fkey",
                        column: x => x.person_id,
                        principalTable: "persons",
                        principalColumn: "person_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "faction_memberships",
                columns: table => new
                {
                    rada_id = table.Column<int>(type: "integer", nullable: false),
                    from_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    to_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    faction_code = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("faction_memberships_pkey", x => new { x.rada_id, x.from_at });
                    table.ForeignKey(
                        name: "faction_memberships_faction_code_fkey",
                        column: x => x.faction_code,
                        principalTable: "rada_factions",
                        principalColumn: "code");
                    table.ForeignKey(
                        name: "faction_memberships_rada_id_fkey",
                        column: x => x.rada_id,
                        principalTable: "deputies",
                        principalColumn: "rada_id");
                });

            migrationBuilder.CreateTable(
                name: "sittings",
                columns: table => new
                {
                    sitting_id = table.Column<string>(type: "text", nullable: false),
                    sitting_date = table.Column<DateOnly>(type: "date", nullable: false),
                    meeting_no = table.Column<short>(type: "smallint", nullable: false),
                    term = table.Column<short>(type: "smallint", nullable: true),
                    session = table.Column<short>(type: "smallint", nullable: true),
                    source_url = table.Column<string>(type: "text", nullable: true),
                    snapshot_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("sittings_pkey", x => x.sitting_id);
                    table.ForeignKey(
                        name: "sittings_snapshot_id_fkey",
                        column: x => x.snapshot_id,
                        principalTable: "source_snapshots",
                        principalColumn: "snapshot_id");
                });

            migrationBuilder.CreateTable(
                name: "speeches",
                columns: table => new
                {
                    speech_id = table.Column<string>(type: "text", nullable: false),
                    question_id = table.Column<long>(type: "bigint", nullable: false),
                    debate_date = table.Column<DateOnly>(type: "date", nullable: false),
                    person_id = table.Column<string>(type: "text", nullable: false),
                    ord = table.Column<int>(type: "integer", nullable: false),
                    speech_type = table.Column<string>(type: "text", nullable: false),
                    amendment_no = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "0"),
                    utterance_ids = table.Column<string[]>(type: "text[]", nullable: false),
                    segment_ids = table.Column<string[]>(type: "text[]", nullable: false),
                    words = table.Column<int>(type: "integer", nullable: false),
                    text_hash = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("speeches_pkey", x => x.speech_id);
                    table.ForeignKey(
                        name: "speeches_person_id_fkey",
                        column: x => x.person_id,
                        principalTable: "persons",
                        principalColumn: "person_id");
                    table.ForeignKey(
                        name: "speeches_question_id_debate_date_fkey",
                        columns: x => new { x.question_id, x.debate_date },
                        principalTable: "debates",
                        principalColumns: new[] { "question_id", "debate_date" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "utterances",
                columns: table => new
                {
                    utterance_id = table.Column<string>(type: "text", nullable: false),
                    sitting_id = table.Column<string>(type: "text", nullable: false),
                    ord = table.Column<int>(type: "integer", nullable: false),
                    person_id = table.Column<string>(type: "text", nullable: true),
                    role = table.Column<string>(type: "text", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    time_exact = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false"),
                    question_id = table.Column<long>(type: "bigint", nullable: true),
                    align_method = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("utterances_pkey", x => x.utterance_id);
                    table.UniqueConstraint("utterances_sitting_id_ord_key", x => new { x.sitting_id, x.ord });
                    table.CheckConstraint("utterances_align_method_check", "align_method IN ('direct', 'fill', 'none')");
                    table.CheckConstraint("utterances_role_check", "role IN ('chair', 'regular', 'guest')");
                    table.ForeignKey(
                        name: "utterances_person_id_fkey",
                        column: x => x.person_id,
                        principalTable: "persons",
                        principalColumn: "person_id");
                    table.ForeignKey(
                        name: "utterances_question_id_fkey",
                        column: x => x.question_id,
                        principalTable: "agenda_questions",
                        principalColumn: "question_id");
                    table.ForeignKey(
                        name: "utterances_sitting_id_fkey",
                        column: x => x.sitting_id,
                        principalTable: "sittings",
                        principalColumn: "sitting_id");
                });

            migrationBuilder.CreateTable(
                name: "segments",
                columns: table => new
                {
                    segment_id = table.Column<string>(type: "text", nullable: false),
                    utterance_id = table.Column<string>(type: "text", nullable: false),
                    ord = table.Column<int>(type: "integer", nullable: false),
                    lang = table.Column<string>(type: "text", nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    tsv = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: true, computedColumnSql: "to_tsvector('simple', text)", stored: true),
                    // Written by hand: bge-m3 embeddings, not in the model until code reads them (SegmentConfiguration).
                    embedding = table.Column<string>(type: "vector(1024)", nullable: true),
                    started_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("segments_pkey", x => x.segment_id);
                    table.UniqueConstraint("segments_utterance_id_ord_key", x => new { x.utterance_id, x.ord });
                    table.ForeignKey(
                        name: "segments_utterance_id_fkey",
                        column: x => x.utterance_id,
                        principalTable: "utterances",
                        principalColumn: "utterance_id");
                });

            migrationBuilder.CreateTable(
                name: "stage_notes",
                columns: table => new
                {
                    sitting_id = table.Column<string>(type: "text", nullable: false),
                    ord = table.Column<int>(type: "integer", nullable: false),
                    utterance_id = table.Column<string>(type: "text", nullable: true),
                    kind = table.Column<string>(type: "text", nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    segment_id = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("stage_notes_pkey", x => new { x.sitting_id, x.ord });
                    table.ForeignKey(
                        name: "stage_notes_segment_id_fkey",
                        column: x => x.segment_id,
                        principalTable: "segments",
                        principalColumn: "segment_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "stage_notes_sitting_id_fkey",
                        column: x => x.sitting_id,
                        principalTable: "sittings",
                        principalColumn: "sitting_id");
                    table.ForeignKey(
                        name: "stage_notes_utterance_id_fkey",
                        column: x => x.utterance_id,
                        principalTable: "utterances",
                        principalColumn: "utterance_id");
                });

            migrationBuilder.CreateTable(
                name: "vote_events",
                columns: table => new
                {
                    vote_event_id = table.Column<int>(type: "integer", nullable: false),
                    question_id = table.Column<long>(type: "bigint", nullable: false),
                    at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: true),
                    polarity = table.Column<short>(type: "smallint", nullable: true),
                    stage = table.Column<string>(type: "text", nullable: true),
                    votes_for = table.Column<int>(type: "integer", nullable: true),
                    votes_against = table.Column<int>(type: "integer", nullable: true),
                    abstain = table.Column<int>(type: "integer", nullable: true),
                    not_voting = table.Column<int>(type: "integer", nullable: true),
                    absent = table.Column<int>(type: "integer", nullable: true),
                    presence = table.Column<int>(type: "integer", nullable: true),
                    total = table.Column<int>(type: "integer", nullable: true),
                    adopted = table.Column<bool>(type: "boolean", nullable: true),
                    anchor_segment_id = table.Column<string>(type: "text", nullable: true),
                    amendment_no = table.Column<int>(type: "integer", nullable: true),
                    target_number = table.Column<string>(type: "text", nullable: true),
                    rule_id = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("vote_events_pkey", x => x.vote_event_id);
                    table.CheckConstraint("vote_events_polarity_check", "polarity IN (-1, 0, 1)");
                    table.ForeignKey(
                        name: "vote_events_anchor_segment_id_fkey",
                        column: x => x.anchor_segment_id,
                        principalTable: "segments",
                        principalColumn: "segment_id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "vote_faction_tallies",
                columns: table => new
                {
                    vote_event_id = table.Column<int>(type: "integer", nullable: false),
                    faction_code = table.Column<short>(type: "smallint", nullable: true),
                    votes_for = table.Column<int>(type: "integer", nullable: false),
                    votes_against = table.Column<int>(type: "integer", nullable: false),
                    abstain = table.Column<int>(type: "integer", nullable: false),
                    not_voting = table.Column<int>(type: "integer", nullable: false),
                    absent = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.ForeignKey(
                        name: "vote_faction_tallies_faction_code_fkey",
                        column: x => x.faction_code,
                        principalTable: "rada_factions",
                        principalColumn: "code");
                    table.ForeignKey(
                        name: "vote_faction_tallies_vote_event_id_fkey",
                        column: x => x.vote_event_id,
                        principalTable: "vote_events",
                        principalColumn: "vote_event_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "vote_records",
                columns: table => new
                {
                    vote_event_id = table.Column<int>(type: "integer", nullable: false),
                    rada_id = table.Column<int>(type: "integer", nullable: false),
                    faction_code = table.Column<short>(type: "smallint", nullable: false),
                    choice = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("vote_records_pkey", x => new { x.vote_event_id, x.rada_id });
                    table.CheckConstraint("vote_records_choice_check", "choice BETWEEN 0 AND 5");
                    table.ForeignKey(
                        name: "vote_records_rada_id_fkey",
                        column: x => x.rada_id,
                        principalTable: "deputies",
                        principalColumn: "rada_id");
                    table.ForeignKey(
                        name: "vote_records_vote_event_id_fkey",
                        column: x => x.vote_event_id,
                        principalTable: "vote_events",
                        principalColumn: "vote_event_id");
                });

            // Written by hand: a unique constraint, as in the schema before EF Core. The model has a unique index here
            // because a key in EF Core cannot hold the nullable from_date (AffiliationConfiguration).
            migrationBuilder.Sql("""
                ALTER TABLE affiliations ADD CONSTRAINT affiliations_person_id_org_id_role_from_date_key
                    UNIQUE NULLS NOT DISTINCT (person_id, org_id, role, from_date);
                """);

            migrationBuilder.CreateIndex(
                name: "affiliations_person_idx",
                table: "affiliations",
                columns: new[] { "person_id", "from_date" });

            migrationBuilder.CreateIndex(
                name: "agenda_questions_family_idx",
                table: "agenda_questions",
                column: "family_key");

            migrationBuilder.CreateIndex(
                name: "analysis_runs_configuration_idx",
                table: "analysis_runs",
                columns: new[] { "model", "prompt_hash", "settings_hash" });

            migrationBuilder.CreateIndex(
                name: "analysis_runs_speech_idx",
                table: "analysis_runs",
                column: "speech_id");

            migrationBuilder.CreateIndex(
                name: "arguments_segment_idx",
                table: "arguments",
                column: "segment_id");

            migrationBuilder.CreateIndex(
                name: "arguments_speech_idx",
                table: "arguments",
                column: "speech_id");

            migrationBuilder.CreateIndex(
                name: "bill_pages_numbers_idx",
                table: "bill_pages",
                column: "numbers")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "bill_pages_title_trgm_idx",
                table: "bill_pages",
                column: "title")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "bills_family_idx",
                table: "bills",
                column: "family_key");

            migrationBuilder.CreateIndex(
                name: "bills_number_idx",
                table: "bills",
                column: "number");

            migrationBuilder.CreateIndex(
                name: "bills_title_trgm_idx",
                table: "bills",
                column: "title")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "chron_events_question_idx",
                table: "chron_events",
                column: "question_id");

            migrationBuilder.CreateIndex(
                name: "chron_events_vote_idx",
                table: "chron_events",
                column: "vote_event_id");

            migrationBuilder.CreateIndex(
                name: "debates_family_idx",
                table: "debates",
                column: "family_key");

            migrationBuilder.CreateIndex(
                name: "deputies_photo_idx",
                table: "deputies",
                column: "photo_id");

            migrationBuilder.CreateIndex(
                name: "deputy_pages_names_trgm_idx",
                table: "deputy_pages",
                column: "names")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "deputy_pages_person_idx",
                table: "deputy_pages",
                column: "person_id");

            migrationBuilder.CreateIndex(
                name: "deputy_pages_rada_ids_idx",
                table: "deputy_pages",
                column: "rada_ids")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "faction_memberships_faction_idx",
                table: "faction_memberships",
                column: "faction_code");

            migrationBuilder.CreateIndex(
                name: "person_names_short_key_idx",
                table: "person_names",
                column: "short_key");

            migrationBuilder.CreateIndex(
                name: "persons_short_key_idx",
                table: "persons",
                column: "short_key");

            migrationBuilder.CreateIndex(
                name: "segments_tsv_idx",
                table: "segments",
                column: "tsv")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "sittings_date_idx",
                table: "sittings",
                column: "sitting_date");

            migrationBuilder.CreateIndex(
                name: "speeches_debate_idx",
                table: "speeches",
                columns: new[] { "question_id", "debate_date" });

            migrationBuilder.CreateIndex(
                name: "speeches_person_idx",
                table: "speeches",
                column: "person_id");

            migrationBuilder.CreateIndex(
                name: "stage_notes_segment_idx",
                table: "stage_notes",
                column: "segment_id");

            migrationBuilder.CreateIndex(
                name: "stage_notes_utterance_idx",
                table: "stage_notes",
                column: "utterance_id");

            migrationBuilder.CreateIndex(
                name: "stances_run_idx",
                table: "stances",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "utterances_person_idx",
                table: "utterances",
                column: "person_id");

            migrationBuilder.CreateIndex(
                name: "utterances_question_idx",
                table: "utterances",
                column: "question_id");

            migrationBuilder.CreateIndex(
                name: "vote_events_anchor_idx",
                table: "vote_events",
                column: "anchor_segment_id");

            migrationBuilder.CreateIndex(
                name: "vote_events_question_idx",
                table: "vote_events",
                column: "question_id");

            migrationBuilder.CreateIndex(
                name: "vote_faction_tallies_faction_idx",
                table: "vote_faction_tallies",
                column: "faction_code");

            // Written by hand: a unique constraint over the nullable faction_code, as in the schema before EF Core
            // (VoteFactionTallyConfiguration).
            migrationBuilder.Sql("""
                ALTER TABLE vote_faction_tallies ADD CONSTRAINT vote_faction_tallies_vote_event_id_faction_code_key
                    UNIQUE NULLS NOT DISTINCT (vote_event_id, faction_code);
                """);

            migrationBuilder.CreateIndex(
                name: "vote_records_deputy_choice_idx",
                table: "vote_records",
                columns: new[] { "rada_id", "vote_event_id" })
                .Annotation("Npgsql:IndexInclude", new[] { "choice" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "affiliations");

            migrationBuilder.DropTable(
                name: "arguments");

            migrationBuilder.DropTable(
                name: "bill_pages");

            migrationBuilder.DropTable(
                name: "bill_passings");

            migrationBuilder.DropTable(
                name: "chron_events");

            migrationBuilder.DropTable(
                name: "deputy_pages");

            migrationBuilder.DropTable(
                name: "faction_memberships");

            migrationBuilder.DropTable(
                name: "ingested_files");

            migrationBuilder.DropTable(
                name: "org_relations");

            migrationBuilder.DropTable(
                name: "person_links");

            migrationBuilder.DropTable(
                name: "person_names");

            migrationBuilder.DropTable(
                name: "pipeline_runs");

            migrationBuilder.DropTable(
                name: "question_reporters");

            migrationBuilder.DropTable(
                name: "speech_analysis_pages");

            migrationBuilder.DropTable(
                name: "speeches");

            migrationBuilder.DropTable(
                name: "stage_notes");

            migrationBuilder.DropTable(
                name: "stances");

            migrationBuilder.DropTable(
                name: "vote_faction_tallies");

            migrationBuilder.DropTable(
                name: "vote_records");

            migrationBuilder.DropTable(
                name: "orgs");

            migrationBuilder.DropTable(
                name: "bills");

            migrationBuilder.DropTable(
                name: "debates");

            migrationBuilder.DropTable(
                name: "analysis_runs");

            migrationBuilder.DropTable(
                name: "rada_factions");

            migrationBuilder.DropTable(
                name: "deputies");

            migrationBuilder.DropTable(
                name: "vote_events");

            migrationBuilder.DropTable(
                name: "segments");

            migrationBuilder.DropTable(
                name: "utterances");

            migrationBuilder.DropTable(
                name: "persons");

            migrationBuilder.DropTable(
                name: "agenda_questions");

            migrationBuilder.DropTable(
                name: "sittings");

            migrationBuilder.DropTable(
                name: "source_snapshots");
        }
    }
}
