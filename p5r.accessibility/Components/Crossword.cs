using p5r.accessibility.Native;
using static p5r.accessibility.Utils;

namespace p5r.accessibility.Components;

/// <summary>
/// Leblanc's crossword. The live board holds the placed tiles and fixed characters.
/// Messages 0 and 2 onward hold the question and clues. Message 1 is the hidden solution.
/// </summary>
internal sealed unsafe class Crossword
{
    private const string TaskName = "cross_word";
    private const int StateGrid = 6, StateTiles = 7, Side = 10, TileCount = 20, TileColumns = 5;
    private const int Read = 0xF19, Cells = 0x46, CellSize = 0xE, TileColumn = 0x5BE, TileRow = 0x5C0, Tiles = 0x5C2;
    private const int DatPointer = 0xF50, BmdPointer = 0xF60, WordTable = 0x240;
    private volatile string? _current;
    internal static volatile bool Choosing;

    private const string Look =
        "A big Q drops in with the question's number as black and white tiles tumble in from the left and settle into a ten " +
        "by ten grid; the question sits at the top right, the twenty letter tiles in four rows of five below it, two boxes " +
        "under them show a Down or Across clue, and the word being filled glows as a row of cyan circles, a red ring on the " +
        "next square.";

    /// <summary>The clue boxes' Down / Across and the question's frame in the game's language, off the crossword's own art
    /// (crossword.spd 13 / 14; 11 + 12 the Asian "第N問"; ScreenWords, RE §153).</summary>
    private static string Way(bool down) => down ? ScreenWords.Get("crossword.down", "Down") : ScreenWords.Get("crossword.across", "Across");

    private static string Question(int number) => ScreenWords.Get("crossword.question", "Question {0}").Replace("{0}", number.ToString());

    private sealed record Word(int X, int Y, bool Down, string Clue);

    private sealed record Puzzle(int Number, Word Question, int Length, List<Word> Words);

    internal Crossword()
    {
        Input.Hotkeys.Register("crossword repeat", 'F', () =>
        {
            if (_current is { } text) Speech.SayAsync(text);
        }, shift: false, ctrl: false);
        new Thread(Poll) { IsBackground = true, Name = "P5RAccess.Crossword" }.Start();
    }

    private void Poll()
    {
        byte* w = stackalloc byte[Read];
        nint owner = 0;
        int previousMode = 0, previousCell = -1, previousTile = -1;
        string board = "";
        Puzzle? puzzle = null;
        while (true)
        {
            Thread.Sleep(40);
            try
            {
                if (!GameHasFocus()) continue;
                nint work = TaskRegistry.WorkOf(TaskRegistry.FindNode(TaskName));
                if (work == 0 || !TryReadRaw(work, w, Read) || *(int*)w is not (StateGrid or StateTiles)
                    || (GameLanguage.IsChinese && w[0xF18] != 0))
                {
                    if (puzzle != null) MenuPanel.Clear(this);
                    _current = null;
                    Choosing = false;
                    puzzle = null;
                    continue;
                }

                int mode = *(int*)w, number = *(int*)(w + 0x38);
                int x = *(short*)(w + 0x3E), y = *(short*)(w + 0x40), cell = y * Side + x;
                int c = *(short*)(w + TileColumn), r = *(short*)(w + TileRow), tile = r * TileColumns + c;
                if ((uint)x >= Side || (uint)y >= Side || (uint)c >= TileColumns || (uint)tile >= TileCount) continue;
                bool entering = puzzle == null || work != owner || puzzle.Number != number + 1;
                if (entering) puzzle = Load(work, number);
                if (puzzle == null) continue;

                var grid = new Grid(w);
                string signature = grid.Signature();
                bool filled = entering || signature != board;
                if (!filled && mode == previousMode && cell == previousCell && (mode == StateGrid || tile == previousTile)) continue;
                Choosing = mode == StateTiles;
                if (filled)
                {
                    MenuPanel.Set(this, $"crossword:{work}:{number}", Rows(grid, puzzle));
                    board = signature;
                }

                string line;
                if (GameLanguage.IsChinese)
                {
                    var page = ChinesePage(grid, puzzle, x, y, tile);
                    _current = page.Full;
                    line = filled ? page.Full : cell != previousCell ? page.Position
                        : mode != previousMode ? (Choosing ? page.Pick : page.Cell) : page.Letter;
                }
                else
                {
                    if (mode == StateGrid) line = SquareLine(grid, puzzle, x, y);
                    else
                    {
                        if (grid.Letter(tile) is not { } letter) continue;
                        line = ModWords.Fill("cross.tile", "{s1}{s2}, row {s3} column {s4}.", ("s1", letter), ("s2", grid.Used(tile) ? ModWords.Get("cross.used", ", used") : ""), ("s3", r + 1), ("s4", c + 1));
                        if (entering || previousMode != StateTiles) line = ModWords.Get("cross.pick_a_letter", "Pick a letter: ") + line;
                    }
                    if (entering)
                    {
                        string intro = ModWords.Fill("cross.intro", "Crossword. {s1}: {s2}. {s3} letters {s4}.", ("s1", Question(puzzle.Number)), ("s2", puzzle.Question.Clue),
                            ("s3", puzzle.Length), ("s4", GameLanguage.IsEnglish ? Way(puzzle.Question.Down).ToLowerInvariant() : Way(puzzle.Question.Down)));
                        line = $"{intro} {line}";
                    }
                }
                if (entering) line = KeyHelp.WithKeys(Looks.After(line, "crossword", Look), "crossword", rows: true);
                Speech.SayAsync(line);
                (owner, previousMode, previousCell, previousTile) = (work, mode, cell, tile);
            }
            catch (Exception ex)
            {
                LogError($"[Crossword] poll failed: {ex.GetType().Name}: {ex.Message}");
                Thread.Sleep(1000);
            }
        }
    }

    /// <summary>"E, 2 of 9 across, 5 of 5 down." — and the clue the game shows on this square ("Down: The final result.").</summary>
    private static string SquareLine(Grid grid, Puzzle puzzle, int x, int y)
    {
        if (!grid.Square(x, y)) return ModWords.Get("cross.no_square", "No square.");
        var parts = new List<string> { grid.LetterAt(x, y) ?? ModWords.Get("cross.blank", "Blank") };
        foreach (bool down in new[] { false, true })
        {
            var (first, length) = grid.Run(x, y, down);
            if (length >= 2) parts.Add($"{ModWords.Of((down ? y : x) - first + 1, length)} {(down ? ModWords.Get("cw.down", "down") : ModWords.Get("cw.across", "across"))}");
        }
        string line = string.Join(", ", parts) + ".";
        int word = grid.ClueWord(x, y);
        if ((uint)word < (uint)puzzle.Words.Count) line += $" {Way(puzzle.Words[word].Down)}: {puzzle.Words[word].Clue}.";
        return line;
    }

    /// <summary>The I J K L rows: the question, each word's clue with its letters so far, the letters left.</summary>
    private static List<Battle.PanelCursor.Row> Rows(Grid grid, Puzzle puzzle)
    {
        var rows = new List<Battle.PanelCursor.Row>();
        void Add(string label, Word word, int length = 0)
        {
            var letters = grid.Letters(word.X, word.Y, word.Down, length);
            rows.Add(new($"{label}: {word.Clue}. {string.Join(" ", letters)}.", letters.Select((l, i) => $"{i + 1}, {l}").ToList()));
        }
        Add($"{Question(puzzle.Number)}, {Way(puzzle.Question.Down).ToLowerInvariant()}", puzzle.Question, puzzle.Length);
        foreach (var word in puzzle.Words) Add(Way(word.Down), word);
        var left = Enumerable.Range(0, TileCount).Where(t => !grid.Used(t)).Select(t => grid.Letter(t) ?? "?").ToList();
        rows.Add(new(left.Count == 0 ? ModWords.Get("cross.no_letters_left", "No letters left.") : ModWords.Fill("cross.letters_left", "Letters left: {s1}.", ("s1", string.Join(", ", left))), left));
        return rows;
    }

    private static (string Full, string Position, string Cell, string Pick, string Letter) ChinesePage(Grid grid, Puzzle puzzle, int x, int y, int tile)
    {
        Word main = puzzle.Question;
        int index = main.Down && x == main.X ? y - main.Y : !main.Down && y == main.Y ? x - main.X : -1;
        string cell = (uint)index < puzzle.Length
            ? ModWords.Fill("cross.main_cell", "Cell {s1} of {s2}", ("s1", index + 1), ("s2", puzzle.Length))
            : ModWords.Fill("cross.coord", "Row {s1}, column {s2}", ("s1", y + 1), ("s2", x + 1));
        string blank = ModWords.Get("cross.blank", "Blank");
        cell += "，" + (grid.LetterAt(x, y) ?? blank);
        if (grid.Fixed(x, y)) cell += "，" + ModWords.Get("cross.fixed", "Fixed character");
        string position = cell;
        foreach (int offset in new[] { 8, 6 })
        {
            int id = grid.ClueWord(x, y, offset);
            if ((uint)id >= puzzle.Words.Count) continue;
            Word word = puzzle.Words[id];
            string letters = string.Join("、", grid.Letters(word.X, word.Y, word.Down));
            position += $"。{Way(word.Down)}：{word.Clue}，" + ModWords.Fill("cross.filled", "Filled: {s1}", ("s1", letters));
        }
        string letter = grid.Letter(tile) ?? blank;
        if (grid.Used(tile)) letter += ModWords.Get("cross.used", ", used");
        string pick = ModWords.Fill("cross.selected", "Selected character: {s1}", ("s1", letter));
        string filled = string.Join("、", grid.Letters(main.X, main.Y, main.Down, puzzle.Length));
        string question = ModWords.Fill("cross.question", "{s1}: {s2}. Entries: {s3}",
            ("s1", Question(puzzle.Number)), ("s2", main.Clue), ("s3", filled));
        return ($"{question}。{position}。{pick}", position, cell, $"{cell}。{pick}", letter);
    }

    /// <summary>The puzzle's question and words from the game's loaded files, or null on any doubt (silence beats a wrong clue).</summary>
    private static Puzzle? Load(nint work, int number)
    {
        if (number < 0) return null;
        nint dat = 0, bmd = 0;
        if (!TryReadRaw(work + DatPointer, &dat, 8) || dat < 0x10000 || !TryReadRaw(work + BmdPointer, &bmd, 8) || bmd < 0x10000) return null;
        ushort* head = stackalloc ushort[5];
        if (!TryReadRaw(dat, head, 10) || head[0] >= Side || head[1] >= Side || head[2] > 1 || head[3] > 11 || head[4] is < 2 or > Side) return null;
        if (MessagePanel.ReadMessageAt(bmd, 0) is not { } question) return null;
        var words = new List<Word>();
        ushort* entry = stackalloc ushort[3];
        for (int k = 0; k < head[3]; k++)
        {
            if (!TryReadRaw(dat + WordTable + k * 0x18, entry, 6) || entry[0] >= Side || entry[1] >= Side || entry[2] > 1) return null;
            if (MessagePanel.ReadMessageAt(bmd, 2 + k) is not { } clue) return null;
            words.Add(new Word(entry[0], entry[1], entry[2] == 1, clue.Trim()));
        }
        return new Puzzle(number + 1, new Word(head[0], head[1], head[2] == 1, question.Trim()), head[4], words);
    }

    /// <summary>The squares and tiles as read this poll (a view over the work's bytes).</summary>
    private readonly struct Grid
    {
        private readonly byte* _w;
        internal Grid(byte* w) => _w = w;

        private byte* Cell(int x, int y) => _w + Cells + (y * Side + x) * CellSize;
        internal bool Square(int x, int y) => (uint)x < Side && (uint)y < Side && Cell(x, y)[11] != 0;
        internal bool Fixed(int x, int y) => GameLanguage.IsChinese && Cell(x, y)[10] == 0;
        internal int ClueWord(int x, int y, int offset = 8) => *(short*)(Cell(x, y) + offset);
        internal bool Used(int t)
        {
            if (!GameLanguage.IsChinese) return *(ushort*)(_w + Tiles + t * 4) == 1;
            for (int k = 0; k < Side * Side; k++)
                if (_w[Cells + k * CellSize + 3] == t) return true;
            return false;
        }

        private static string? Character(ushort code)
        {
            if (code == 0) return null;
            string s = GameText.Glyph((byte)(code >> 8), (byte)code);
            return s.Length > 0 ? s : null;
        }

        internal string? Letter(int t) => (uint)t < TileCount ? Character(*(ushort*)(_w + Tiles + t * 4 + 2)) : null;

        internal string? LetterAt(int x, int y)
        {
            byte* cell = Cell(x, y);
            return Fixed(x, y) ? Character(*(ushort*)(cell + 12)) : Letter(cell[3]);
        }

        /// <summary>The run of squares through (x, y) along a direction: its first index along it and its length.</summary>
        internal (int First, int Length) Run(int x, int y, bool down)
        {
            if (!Square(x, y)) return (0, 0);
            int dx = down ? 0 : 1, dy = down ? 1 : 0, a = x, b = y;
            while (Square(a - dx, b - dy)) { a -= dx; b -= dy; }
            int first = down ? b : a, length = 0;
            while (Square(a, b)) { length++; a += dx; b += dy; }
            return (first, length);
        }

        internal List<string> Letters(int x, int y, bool down, int length = 0)
        {
            if (!GameLanguage.IsChinese)
            {
                var run = Run(x, y, down);
                if (down) y = run.First; else x = run.First;
            }
            var letters = new List<string>();
            while (Square(x, y) && (length == 0 || letters.Count < length))
            {
                letters.Add(LetterAt(x, y) ?? ModWords.Get("cross.blank_lower", "blank"));
                if (down) y++; else x++;
            }
            return letters;
        }

        internal string Signature()
        {
            var sb = new System.Text.StringBuilder(Side * Side + TileCount);
            for (int k = 0; k < Side * Side; k++) sb.Append((char)(_w[Cells + k * CellSize + 3] + 1));
            if (!GameLanguage.IsChinese)
                for (int t = 0; t < TileCount; t++) sb.Append(Used(t) ? '1' : '0');
            return sb.ToString();
        }
    }
}
