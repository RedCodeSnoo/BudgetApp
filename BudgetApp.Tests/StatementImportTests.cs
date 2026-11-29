using System.Text;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Import;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;

namespace BudgetApp.Tests;

// Import des relevés bancaires (demande de l'utilisateur du 2026-11-25) : lecture CSV, OFX, QIF, doublons, catégorie proposée.
public class StatementImportTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    [Theory]
    [InlineData("12,50", 1250)]
    [InlineData("-12,50", -1250)]
    [InlineData("12.5", 1250)]
    [InlineData("1 234,56", 123456)]
    [InlineData("1 234,56 €", 123456)]
    [InlineData("1.234,56", 123456)]
    [InlineData("1,234.56", 123456)]
    [InlineData("1.234.567", 123456700)]
    [InlineData("(45,00)", -4500)]
    [InlineData("45,00-", -4500)]
    [InlineData("+3", 300)]
    [InlineData("−12,00", -1200)]
    [InlineData("0,01", 1)]
    [InlineData("1'234.50", 123450)]
    [InlineData(",50", 50)]
    public void Les_montants_des_banques_sont_lus_au_centime(string text, long cents)
    {
        Assert.True(StatementValues.TryParseAmount(text, out var amount));
        Assert.Equal(cents, amount.Cents);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12,345")]
    [InlineData("1.234")]
    [InlineData("12,3456")]
    [InlineData("1.23.45")]
    [InlineData("1,234,56")]
    [InlineData("12,")]
    [InlineData("-")]
    [InlineData("1.234.56,00")]
    public void Un_montant_ambigu_ou_illisible_est_refuse_sans_arrondi(string text) =>
        Assert.False(StatementValues.TryParseAmount(text, out _));

    [Theory]
    [InlineData("03/11/2026", 2026, 11, 3)]
    [InlineData("3/11/26", 2026, 11, 3)]
    [InlineData("2026-11-03", 2026, 11, 3)]
    [InlineData("03.11.2026", 2026, 11, 3)]
    [InlineData("20261103", 2026, 11, 3)]
    [InlineData("20261103120000[+1:CET]", 2026, 11, 3)]
    [InlineData("29/02/2028", 2028, 2, 29)]
    public void Les_dates_des_banques_sont_lues_jour_avant_mois(string text, int y, int m, int d)
    {
        Assert.True(StatementValues.TryParseDate(text, out var date));
        Assert.Equal(D(y, m, d), date);
    }

    [Theory]
    [InlineData("29/02/2027")]
    [InlineData("31/04/2026")]
    [InlineData("hier")]
    [InlineData("")]
    public void Une_date_impossible_est_refusee(string text) => Assert.False(StatementValues.TryParseDate(text, out _));

    [Fact]
    public void Un_csv_francais_avec_introduction_est_reconnu()
    {
        const string csv = "Compte courant n° 123\r\nSolde au 03/11/2026;1 200,00\r\n\r\nDate opération;Date valeur;Libellé;Montant\r\n"
            + "03/11/2026;04/11/2026;CB CARREFOUR 02/11;-45,30\r\n04/11/2026;04/11/2026;\"VIR SALAIRE; NOVEMBRE\";2 100,00\r\n";

        var analysis = CsvStatement.Analyze(csv);
        var read = CsvStatement.Read(analysis.Rows, analysis.HeaderIndex, analysis.SuggestedMap!);

        Assert.Equal(';', analysis.Separator);
        Assert.Equal(new CsvColumnMap(0, 2, 3, null, null), analysis.SuggestedMap);
        Assert.Empty(read.Errors);
        Assert.Equal([(D(2026, 11, 3), "CB CARREFOUR 02/11", -4530L), (D(2026, 11, 4), "VIR SALAIRE; NOVEMBRE", 210000L)],
            read.Lines.Select(l => (l.Date, l.Description, l.Amount.Cents)));
    }

    [Fact]
    public void Un_releve_au_format_de_la_banque_postale_est_reconnu()
    {
        // Copie anonymisée du format : lignes d'introduction, « Montant(EUROS) », Windows-1252, fins de ligne CRLF.
        var text = """
            Numéro Compte   ;0000000X000
            Type         ;CCP
            Compte tenu en  ;euros
            Date            ;25/11/2026
            Solde (EUROS)   ;1215,60

            Date;Libellé;Montant(EUROS)
            23/11/2026;"VIREMENT DE CAISSE MALADIE REFERENCE : 0189";722,07
            13/11/2026;"PRELEVEMENT DE SUPERMARCHE REF : CBSDD2026 88PS2P";-90,00
            """;
        var bytes = Encoding.Latin1.GetBytes(text.Replace("\r\n", "\n").Replace("\n", "\r\n"));

        var analysis = CsvStatement.Analyze(StatementReader.Decode(bytes));
        var read = CsvStatement.Read(analysis.Rows, analysis.HeaderIndex, analysis.SuggestedMap!);

        Assert.Equal(new CsvColumnMap(0, 1, 2, null, null), analysis.SuggestedMap);
        Assert.Empty(read.Errors);
        Assert.Equal([72207L, -9000L], read.Lines.Select(l => l.Amount.Cents));
        Assert.Equal(["VIREMENT DE CAISSE MALADIE", "PRELEVEMENT DE SUPERMARCHE"], read.Lines.Select(l => ImportPlanner.CleanDescription(l.Description)));
    }

    [Fact]
    public void Un_releve_au_format_du_credit_agricole_est_reconnu()
    {
        // Copie anonymisée du format : « Date d'opération;Libellé;Débit euros;Crédit euros; », libellés sur plusieurs lignes entre guillemets,
        // symbole euro en Windows-1252 (0x80) : le fichier n'est pas de l'UTF-8 valide.
        var text = """

            Téléchargement du 25/11/2026;

            M. TITULAIRE
            Compte de Dépôt carte n° 000;
            Solde au 25/11/2026 4 174,38 EURO

            Liste des opérations du compte entre le 25/10/2026 et le 25/11/2026;

            Date d'opération;Libellé;Débit euros;Crédit euros;
            24/11/2026;"Cotisation
            Cotisation carte


            ";3,00;;
            02/11/2026;"Virement reçu
            WEB AMI

            ";;25,00;


            """;
        var bytes = Encoding.Latin1.GetBytes(text.Replace("\r\n", "\n").Replace("EURO", "\u0080"));

        var analysis = CsvStatement.Analyze(StatementReader.Decode(bytes));
        var read = CsvStatement.Read(analysis.Rows, analysis.HeaderIndex, analysis.SuggestedMap!);

        Assert.Equal(new CsvColumnMap(0, 1, null, 2, 3), analysis.SuggestedMap);
        Assert.Empty(read.Errors);
        Assert.Equal([(D(2026, 11, 24), "Cotisation Cotisation carte", -300L), (D(2026, 11, 2), "Virement reçu WEB AMI", 2500L)],
            read.Lines.Select(l => (l.Date, ImportPlanner.CleanDescription(l.Description), l.Amount.Cents)));
    }

    [Theory]
    [InlineData("Date valeur;Date opération;Libellé;Montant", 1)]
    [InlineData("Date de valeur;Intitulé;Somme", 0)]
    public void La_date_d_operation_est_preferee_a_la_date_de_valeur(string header, int dateColumn) =>
        Assert.Equal(dateColumn, CsvStatement.MapHeaders(CsvStatement.SplitFields(header, ';'))!.Date);

    [Fact]
    public void Les_colonnes_debit_et_credit_donnent_le_signe()
    {
        const string csv = "Date,Description,Débit,Crédit\n01/11/2026,Loyer,650.00,\n02/11/2026,Remboursement,,20.00\n03/11/2026,Frais,-2.50,\n";

        var analysis = CsvStatement.Analyze(csv);
        var read = CsvStatement.Read(analysis.Rows, analysis.HeaderIndex, analysis.SuggestedMap!);

        Assert.Equal(',', analysis.Separator);
        Assert.Equal(new CsvColumnMap(0, 1, null, 2, 3), analysis.SuggestedMap);
        Assert.Equal([-65000L, 2000L, -250L], read.Lines.Select(l => l.Amount.Cents));
    }

    [Theory]
    [InlineData("-12,50", "-12,50")]
    [InlineData("  Paiement\n  par   carte ", "Paiement par carte")]
    [InlineData("Cotisation carte 534102XXXXX2119 - Fourniture d'une carte", "Cotisation carte 534102XXXXX2119 - Four…")] // 40 caractères en tout
    [InlineData(null, "")]
    public void Le_texte_cite_dans_un_message_tient_sur_une_ligne_courte(string? text, string expected) =>
        Assert.Equal(expected, StatementValues.Preview(text));

    [Fact]
    public void Une_ligne_illisible_est_signalee_et_les_autres_sont_lues()
    {
        const string csv = "Date;Libellé;Montant\n01/11/2026;A;-1,00\n31/11/2026;B;-2,00\n02/11/2026;C;beaucoup\n03/11/2026;D;\n04/11/2026;E;5\n";

        var analysis = CsvStatement.Analyze(csv);
        var read = CsvStatement.Read(analysis.Rows, analysis.HeaderIndex, analysis.SuggestedMap!);

        Assert.Equal(["A", "E"], read.Lines.Select(l => l.Description));
        Assert.Equal(3, read.Errors.Count);
        Assert.Contains("date", read.Errors[0].Message);
        Assert.Contains("montant", read.Errors[1].Message);
    }

    [Fact]
    public void Un_csv_sans_en_tete_reconnu_demande_les_colonnes()
    {
        var analysis = CsvStatement.Analyze("01/11/2026;Loyer;-650\n02/11/2026;Pain;-1,20\n");

        Assert.Equal(-1, analysis.HeaderIndex);
        Assert.Null(analysis.SuggestedMap);
        var read = CsvStatement.Read(analysis.Rows, -1, new CsvColumnMap(0, 1, 2, null, null));
        Assert.Equal([-65000L, -120L], read.Lines.Select(l => l.Amount.Cents));
    }

    [Fact]
    public void Les_guillemets_doubles_et_les_separateurs_entre_guillemets_sont_respectes()
    {
        Assert.Equal(["a", "b;c", "d \"e\""], CsvStatement.SplitFields("a;\"b;c\";\"d \"\"e\"\"\"", ';'));
    }

    [Fact]
    public void Un_ofx_sgml_est_lu()
    {
        const string ofx = "OFXHEADER:100\nDATA:OFXSGML\n<OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><BANKTRANLIST>\n"
            + "<STMTTRN>\n<TRNTYPE>DEBIT\n<DTPOSTED>20261103\n<TRNAMT>-45.30\n<FITID>1\n<NAME>CB CARREFOUR\n<MEMO>02/11\n"
            + "<STMTTRN>\n<TRNTYPE>CREDIT\n<DTPOSTED>20261104120000\n<TRNAMT>2100,00\n<NAME>SALAIRE &amp; PRIME\n"
            + "</BANKTRANLIST></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>";

        Assert.Equal(StatementFormat.Ofx, StatementReader.Detect(ofx));
        var read = OfxStatement.Read(ofx);

        Assert.Empty(read.Errors);
        Assert.Equal([(D(2026, 11, 3), "CB CARREFOUR 02/11", -4530L), (D(2026, 11, 4), "SALAIRE & PRIME", 210000L)],
            read.Lines.Select(l => (l.Date, l.Description, l.Amount.Cents)));
    }

    [Fact]
    public void Un_ofx_xml_avec_balises_fermees_est_lu()
    {
        const string ofx = "<?xml version=\"1.0\"?><OFX><STMTTRN><DTPOSTED>20261101</DTPOSTED><TRNAMT>-9.99</TRNAMT><NAME>Musique</NAME></STMTTRN>"
            + "<STMTTRN><DTPOSTED>nulle</DTPOSTED><TRNAMT>-1</TRNAMT></STMTTRN></OFX>";

        var read = OfxStatement.Read(ofx);

        Assert.Equal([(D(2026, 11, 1), "Musique", -999L)], read.Lines.Select(l => (l.Date, l.Description, l.Amount.Cents)));
        Assert.Single(read.Errors);
    }

    [Fact]
    public void Un_qif_est_lu_en_jour_mois_annee()
    {
        const string qif = "!Type:Bank\nD03/11/2026\nT-45,30\nPCARREFOUR\n^\nD04/11'26\nU2 100,00\nPEmployeur\nMSalaire\n^\n";

        Assert.Equal(StatementFormat.Qif, StatementReader.Detect(qif));
        var read = QifStatement.Read(qif);

        Assert.Empty(read.Errors);
        Assert.Equal([(D(2026, 11, 3), "CARREFOUR", -4530L), (D(2026, 11, 4), "Employeur Salaire", 210000L)],
            read.Lines.Select(l => (l.Date, l.Description, l.Amount.Cents)));
    }

    [Fact]
    public void Le_texte_est_decode_en_utf8_ou_en_windows_1252()
    {
        Assert.Equal("Libellé", StatementReader.Decode([.. new byte[] { 0xEF, 0xBB, 0xBF }, .. Encoding.UTF8.GetBytes("Libellé")]));
        Assert.Equal("Libellé", StatementReader.Decode(Encoding.UTF8.GetBytes("Libellé")));
        Assert.Equal("Libellé 12 €", StatementReader.Decode([0x4C, 0x69, 0x62, 0x65, 0x6C, 0x6C, 0xE9, 0x20, 0x31, 0x32, 0x20, 0x80]));
        Assert.Equal(StatementFormat.Csv, StatementReader.Detect("Date;Libellé;Montant"));
    }

    private static readonly Category Food = new(10, "Courses", CategoryKind.Expense, CategoryState.Active, null, null);
    private static readonly Category Leisure = new(12, "Loisirs", CategoryKind.Expense, CategoryState.Active, null, null);
    private static readonly Category Old = new(13, "Ancienne", CategoryKind.Expense, CategoryState.Inactive, null, null);
    private static readonly Category Salary = new(11, "Salaire", CategoryKind.Income, CategoryState.Active, null, null);
    private static readonly Category[] Categories = [Food, Leisure, Old, Salary];

    private static Operation Op(long id, OperationType type, long cents, DateOnly date, string description = "x", long account = 1, long? destination = null, long? category = null) =>
        new(id, type, date, description, Money.FromCents(cents), account, destination, DeletedAccountMark.None, category, null, null, null, date, date);

    private static StatementLine Line(int n, DateOnly date, long cents, string description = "Ligne") => new(n, date, description, Money.FromCents(cents));

    [Fact]
    public void Une_ligne_deja_saisie_est_un_doublon_compte_une_seule_fois()
    {
        var existing = new[] { Op(1, OperationType.Expense, 4530, D(2026, 11, 3)) };
        var lines = new[] { Line(1, D(2026, 11, 3), -4530), Line(2, D(2026, 11, 3), -4530), Line(3, D(2026, 11, 4), -4530), Line(4, D(2026, 11, 3), 4530) };

        var plan = ImportPlanner.Plan(lines, 1, existing, Categories);

        Assert.Equal([ImportLineStatus.Duplicate, ImportLineStatus.New, ImportLineStatus.New, ImportLineStatus.New], plan.Select(c => c.Status));
    }

    [Fact]
    public void Les_doublons_tiennent_compte_du_sens_des_virements_et_du_compte()
    {
        var existing = new[]
        {
            Op(1, OperationType.Transfer, 10000, D(2026, 11, 3), account: 2, destination: 1),
            Op(2, OperationType.Transfer, 5000, D(2026, 11, 3), account: 1, destination: 2),
            Op(3, OperationType.Expense, 700, D(2026, 11, 3), account: 2),
            Op(4, OperationType.Adjustment, -300, D(2026, 11, 3)),
        };
        var lines = new[] { Line(1, D(2026, 11, 3), 10000), Line(2, D(2026, 11, 3), -5000), Line(3, D(2026, 11, 3), -700), Line(4, D(2026, 11, 3), -300) };

        var plan = ImportPlanner.Plan(lines, 1, existing, Categories);

        Assert.Equal([ImportLineStatus.Duplicate, ImportLineStatus.Duplicate, ImportLineStatus.New, ImportLineStatus.Duplicate], plan.Select(c => c.Status));
    }

    [Fact]
    public void Le_signe_donne_le_type_et_le_montant_est_positif()
    {
        var plan = ImportPlanner.Plan([Line(1, D(2026, 11, 3), -4530), Line(2, D(2026, 11, 3), 210000), Line(3, D(2026, 11, 3), 0)], 1, [], Categories);

        Assert.Equal([(OperationType.Expense, 4530L), (OperationType.Income, 210000L)], plan.Take(2).Select(c => (c.Type, c.Amount.Cents)));
        Assert.Equal(ImportLineStatus.ZeroAmount, plan[2].Status);
        Assert.Throws<ArgumentException>(() => ImportPlanner.ToInput(plan[2], 1, null));
        var input = ImportPlanner.ToInput(plan[0], 7, 10);
        Assert.Equal((OperationType.Expense, 4530L, 7L, (long?)10, D(2026, 11, 3)), (input.Type, input.Amount.Cents, input.AccountId, input.CategoryId, input.Date));
    }

    [Fact]
    public void La_categorie_proposee_vient_des_operations_au_libelle_semblable()
    {
        var existing = new[]
        {
            Op(1, OperationType.Expense, 100, D(2026, 9, 1), "CB CARREFOUR 01/09", category: 10),
            Op(2, OperationType.Expense, 100, D(2026, 10, 1), "Carte Carrefour 01/10", category: 10),
            Op(3, OperationType.Expense, 100, D(2026, 10, 5), "CARREFOUR", category: 12),
            Op(4, OperationType.Income, 100, D(2026, 10, 5), "VIR SEPA EMPLOYEUR SA", category: 11),
            Op(5, OperationType.Expense, 100, D(2026, 10, 5), "PRLV ANCIEN", category: 13),
            Op(6, OperationType.Expense, 100, D(2026, 10, 6), "NETFLIX.COM 123", category: 12),
        };
        var lines = new[]
        {
            Line(1, D(2026, 11, 3), -2000, "CB CARREFOUR 02/11"),
            Line(2, D(2026, 11, 3), 2000, "CB CARREFOUR 02/11"),
            Line(3, D(2026, 11, 3), 200000, "VIR EMPLOYEUR SA NOVEMBRE"),
            Line(4, D(2026, 11, 3), -100, "PRLV ANCIEN"),
            Line(5, D(2026, 11, 3), -100, "Netflix.com 999"),
            Line(6, D(2026, 11, 3), -100, "12/11 4512"),
        };

        var plan = ImportPlanner.Plan(lines, 1, existing, Categories);

        Assert.Equal([10L, null, 11L, null, 12L, null], plan.Select(c => c.SuggestedCategoryId));
    }

    [Fact]
    public void A_egalite_la_categorie_la_plus_recente_est_proposee()
    {
        var existing = new[]
        {
            Op(1, OperationType.Expense, 100, D(2026, 9, 1), "BOULANGERIE", category: 10),
            Op(2, OperationType.Expense, 100, D(2026, 10, 1), "BOULANGERIE", category: 12),
        };

        var plan = ImportPlanner.Plan([Line(1, D(2026, 11, 3), -100, "boulangerie")], 1, existing, Categories);

        Assert.Equal(12L, plan[0].SuggestedCategoryId);
    }

    [Theory]
    [InlineData("CB CARREFOUR 12/11", "carrefour")]
    [InlineData("PRLV SEPA Électricité de France", "electricite france")]
    [InlineData("  ", "")]
    public void La_cle_de_libelle_retire_le_bruit_bancaire(string description, string key) => Assert.Equal(key, ImportPlanner.DescriptionKey(description));

    [Fact]
    public void Le_libelle_est_nettoye_et_coupe_a_la_longueur_maximale()
    {
        Assert.Equal("A B", ImportPlanner.CleanDescription("  A   B "));
        Assert.Equal(ImportPlanner.DefaultDescription, ImportPlanner.CleanDescription(" "));
        Assert.Equal(OperationLimits.DescriptionMaxLength, ImportPlanner.CleanDescription(new string('x', 250)).Length);
    }
}
