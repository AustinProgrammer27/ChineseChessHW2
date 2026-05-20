using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Media;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ChineseChessHW2
{
    public enum PieceSide
    {
        Red,
        Black
    }

    public enum PieceType
    {
        King,
        Guard,
        Elephant,
        Rook,
        Horse,
        Cannon,
        Pawn
    }

    public class Piece
    {
        public PieceType Type { get; private set; }
        public PieceSide Side { get; private set; }
        public Image Image { get; private set; }

        public Piece(PieceType type, PieceSide side)
        {
            Type = type;
            Side = side;
            Image = PieceImageFactory.Create(type, side);
        }
    }

    public static class PieceImageFactory
    {
        public static Image Create(PieceType type, PieceSide side)
        {
            int size = 74;
            Bitmap bmp = new Bitmap(size, size);

            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Color fill = side == PieceSide.Red ? Color.FromArgb(255, 245, 235) : Color.FromArgb(235, 235, 235);
                Color border = side == PieceSide.Red ? Color.Firebrick : Color.Black;
                Color text = side == PieceSide.Red ? Color.Firebrick : Color.Black;

                using (SolidBrush brush = new SolidBrush(fill))
                using (Pen pen = new Pen(border, 3))
                {
                    g.FillEllipse(brush, 3, 3, size - 6, size - 6);
                    g.DrawEllipse(pen, 3, 3, size - 6, size - 6);
                    g.DrawEllipse(pen, 8, 8, size - 16, size - 16);
                }

                string word = GetChineseName(type, side);
                using (Font font = new Font("Microsoft JhengHei", 31, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush textBrush = new SolidBrush(text))
                using (StringFormat format = new StringFormat())
                {
                    format.Alignment = StringAlignment.Center;
                    format.LineAlignment = StringAlignment.Center;
                    g.DrawString(word, font, textBrush, new RectangleF(0, 0, size, size), format);
                }
            }

            return bmp;
        }

        private static string GetChineseName(PieceType type, PieceSide side)
        {
            if (side == PieceSide.Red)
            {
                switch (type)
                {
                    case PieceType.King: return "帥";
                    case PieceType.Guard: return "仕";
                    case PieceType.Elephant: return "相";
                    case PieceType.Rook: return "車";
                    case PieceType.Horse: return "馬";
                    case PieceType.Cannon: return "炮";
                    case PieceType.Pawn: return "兵";
                }
            }
            else
            {
                switch (type)
                {
                    case PieceType.King: return "將";
                    case PieceType.Guard: return "士";
                    case PieceType.Elephant: return "象";
                    case PieceType.Rook: return "車";
                    case PieceType.Horse: return "馬";
                    case PieceType.Cannon: return "砲";
                    case PieceType.Pawn: return "卒";
                }
            }

            return "?";
        }
    }

    public class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }

    public class ChessForm : Form
    {
        private const int Rows = 10;
        private const int Cols = 9;
        private const int CellSize = 82;
        private const int MarginX = 105;
        private const int MarginY = 90;
        private const int PieceSize = 74;

        private Piece[,] board = new Piece[Rows, Cols];
        private PieceSide currentTurn = PieceSide.Red;
        private int selectedRow = -1;
        private int selectedCol = -1;
        private bool gameOver = false;
        private readonly List<Point> legalHints = new List<Point>();
        // v13：不再判定「被將軍就輸」。
        // 遊戲只在一方吃掉對方的將 / 帥時結束。
        private readonly List<Point> unsafeBasicHints = new List<Point>();

        private Panel mainPanel;
        private DoubleBufferedPanel boardPanel;
        private Panel logSidePanel;
        private FlowLayoutPanel moveLogPanel;
        private Label statusLabel;
        private Button restartButton;
        private Button voiceButton;
        private int moveNumber = 0;
        private bool voiceEnabled = true;
        // v6：預設使用 Windows 內建 SAPI 自然語音，不再優先播放較生硬的 wav 檔。
        // 若使用者電腦沒有可用語音，才會嘗試播放 Voice 資料夾中的備用音檔。
        private bool preferNaturalSystemVoice = true;
        private readonly object speechLock = new object();
        // v8：避免使用者連續點擊時，相同語音被重複排隊播放。
        // 同一段語音若正在播放或剛播放過，會自動略過，讓提示聽起來更乾淨。
        private readonly object voiceStateLock = new object();
        private readonly HashSet<string> activeVoicePrompts = new HashSet<string>();
        private readonly Dictionary<string, DateTime> lastVoicePromptTimes = new Dictionary<string, DateTime>();
        private const int SameVoiceCooldownMilliseconds = 2500;

        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new ChessForm());
        }

        public ChessForm()
        {
            Text = "作業二：雙人象棋（語音提示、走棋紀錄、吃將獲勝）";
            Width = 1280;
            Height = 1000;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Font = new Font("Microsoft JhengHei", 10F, FontStyle.Regular);

            InitializeControls();
            ResetGame();
        }

        private void InitializeControls()
        {
            // v7 版面修正：改用 TableLayoutPanel 分成「上方狀態列」與「下方遊戲區」。
            // 如此不管視窗大小或 Dock 順序如何，上方狀態列都不會蓋住棋盤。
            TableLayoutPanel rootLayout = new TableLayoutPanel();
            rootLayout.Dock = DockStyle.Fill;
            rootLayout.RowCount = 2;
            rootLayout.ColumnCount = 1;
            rootLayout.Margin = new Padding(0);
            rootLayout.Padding = new Padding(0);
            rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72F));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Controls.Add(rootLayout);

            Panel topPanel = new Panel();
            topPanel.Dock = DockStyle.Fill;
            topPanel.BackColor = Color.FromArgb(45, 32, 24);
            rootLayout.Controls.Add(topPanel, 0, 0);

            mainPanel = new Panel();
            mainPanel.Dock = DockStyle.Fill;
            mainPanel.BackColor = Color.FromArgb(238, 190, 125);
            rootLayout.Controls.Add(mainPanel, 0, 1);

            statusLabel = new Label();
            statusLabel.Left = 18;
            statusLabel.Top = 15;
            statusLabel.Width = 820;
            statusLabel.Height = 42;
            statusLabel.ForeColor = Color.White;
            statusLabel.Font = new Font("Microsoft JhengHei", 16F, FontStyle.Bold);
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            topPanel.Controls.Add(statusLabel);

            voiceButton = new Button();
            voiceButton.Text = "語音：開";
            voiceButton.Left = 925;
            voiceButton.Top = 16;
            voiceButton.Width = 115;
            voiceButton.Height = 40;
            voiceButton.ForeColor = Color.White;
            voiceButton.BackColor = Color.FromArgb(45, 32, 24);
            voiceButton.Font = new Font("Microsoft JhengHei", 10F, FontStyle.Bold);
            voiceButton.FlatStyle = FlatStyle.Flat;
            voiceButton.FlatAppearance.BorderSize = 2;
            voiceButton.FlatAppearance.BorderColor = Color.FromArgb(135, 190, 255);
            voiceButton.UseVisualStyleBackColor = false;
            voiceButton.Click += delegate
            {
                voiceEnabled = !voiceEnabled;
                voiceButton.Text = voiceEnabled ? "語音：開" : "語音：關";
                if (!voiceEnabled)
                {
                    ClearVoicePromptState();
                }
                else
                {
                    PlayVoicePrompt("voice_on.wav", "語音提示已開啟。現在會用比較自然的語速播報。 ");
                }
            };
            topPanel.Controls.Add(voiceButton);

            restartButton = new Button();
            restartButton.Text = "重新開始";
            restartButton.Left = 1050;
            restartButton.Top = 16;
            restartButton.Width = 150;
            restartButton.Height = 40;
            restartButton.ForeColor = Color.White;
            restartButton.BackColor = Color.FromArgb(45, 32, 24);
            restartButton.Font = new Font("Microsoft JhengHei", 10F, FontStyle.Bold);
            restartButton.FlatStyle = FlatStyle.Flat;
            restartButton.FlatAppearance.BorderSize = 2;
            restartButton.FlatAppearance.BorderColor = Color.FromArgb(235, 225, 215);
            restartButton.UseVisualStyleBackColor = false;
            restartButton.Click += delegate { ResetGame(); };
            topPanel.Controls.Add(restartButton);

            logSidePanel = new Panel();
            logSidePanel.Dock = DockStyle.Right;
            logSidePanel.Width = 340;
            logSidePanel.Padding = new Padding(12);
            logSidePanel.BackColor = Color.FromArgb(250, 244, 235);
            mainPanel.Controls.Add(logSidePanel);

            Panel logHeaderPanel = new Panel();
            logHeaderPanel.Dock = DockStyle.Top;
            logHeaderPanel.Height = 92;
            logHeaderPanel.BackColor = Color.FromArgb(250, 244, 235);
            logSidePanel.Controls.Add(logHeaderPanel);

            Label logTitle = new Label();
            logTitle.Left = 0;
            logTitle.Top = 0;
            logTitle.Width = 305;
            logTitle.Height = 42;
            logTitle.Text = "走棋紀錄 Log";
            logTitle.TextAlign = ContentAlignment.MiddleLeft;
            logTitle.Font = new Font("Microsoft JhengHei", 17F, FontStyle.Bold);
            logTitle.ForeColor = Color.FromArgb(75, 45, 25);
            logHeaderPanel.Controls.Add(logTitle);

            Label logHint = new Label();
            logHint.Left = 0;
            logHint.Top = 42;
            logHint.Width = 305;
            logHint.Height = 48;
            logHint.Text = "紅方步驟會以紅色卡片顯示，黑方步驟會以黑色卡片顯示。";
            logHint.TextAlign = ContentAlignment.MiddleLeft;
            logHint.Font = new Font("Microsoft JhengHei", 9.5F, FontStyle.Regular);
            logHint.ForeColor = Color.FromArgb(90, 70, 55);
            logHeaderPanel.Controls.Add(logHint);

            moveLogPanel = new FlowLayoutPanel();
            moveLogPanel.Dock = DockStyle.Fill;
            moveLogPanel.AutoScroll = true;
            moveLogPanel.WrapContents = false;
            moveLogPanel.FlowDirection = FlowDirection.TopDown;
            moveLogPanel.Padding = new Padding(0, 8, 0, 0);
            moveLogPanel.BackColor = Color.FromArgb(250, 244, 235);
            moveLogPanel.Resize += delegate { ResizeLogCards(); };
            logSidePanel.Controls.Add(moveLogPanel);
            logHeaderPanel.BringToFront();

            boardPanel = new DoubleBufferedPanel();
            boardPanel.Dock = DockStyle.Fill;
            boardPanel.BackColor = Color.FromArgb(238, 190, 125);
            boardPanel.Paint += BoardPanel_Paint;
            boardPanel.MouseClick += BoardPanel_MouseClick;
            mainPanel.Controls.Add(boardPanel);
            logSidePanel.BringToFront();
        }

        private void ResetGame()
        {
            board = new Piece[Rows, Cols];
            currentTurn = PieceSide.Red;
            selectedRow = -1;
            selectedCol = -1;
            legalHints.Clear();
            unsafeBasicHints.Clear();
            gameOver = false;
            moveNumber = 0;
            if (moveLogPanel != null)
            {
                moveLogPanel.Controls.Clear();
            }

            // 黑方
            board[0, 0] = new Piece(PieceType.Rook, PieceSide.Black);
            board[0, 1] = new Piece(PieceType.Horse, PieceSide.Black);
            board[0, 2] = new Piece(PieceType.Elephant, PieceSide.Black);
            board[0, 3] = new Piece(PieceType.Guard, PieceSide.Black);
            board[0, 4] = new Piece(PieceType.King, PieceSide.Black);
            board[0, 5] = new Piece(PieceType.Guard, PieceSide.Black);
            board[0, 6] = new Piece(PieceType.Elephant, PieceSide.Black);
            board[0, 7] = new Piece(PieceType.Horse, PieceSide.Black);
            board[0, 8] = new Piece(PieceType.Rook, PieceSide.Black);
            board[2, 1] = new Piece(PieceType.Cannon, PieceSide.Black);
            board[2, 7] = new Piece(PieceType.Cannon, PieceSide.Black);
            board[3, 0] = new Piece(PieceType.Pawn, PieceSide.Black);
            board[3, 2] = new Piece(PieceType.Pawn, PieceSide.Black);
            board[3, 4] = new Piece(PieceType.Pawn, PieceSide.Black);
            board[3, 6] = new Piece(PieceType.Pawn, PieceSide.Black);
            board[3, 8] = new Piece(PieceType.Pawn, PieceSide.Black);

            // 紅方
            board[9, 0] = new Piece(PieceType.Rook, PieceSide.Red);
            board[9, 1] = new Piece(PieceType.Horse, PieceSide.Red);
            board[9, 2] = new Piece(PieceType.Elephant, PieceSide.Red);
            board[9, 3] = new Piece(PieceType.Guard, PieceSide.Red);
            board[9, 4] = new Piece(PieceType.King, PieceSide.Red);
            board[9, 5] = new Piece(PieceType.Guard, PieceSide.Red);
            board[9, 6] = new Piece(PieceType.Elephant, PieceSide.Red);
            board[9, 7] = new Piece(PieceType.Horse, PieceSide.Red);
            board[9, 8] = new Piece(PieceType.Rook, PieceSide.Red);
            board[7, 1] = new Piece(PieceType.Cannon, PieceSide.Red);
            board[7, 7] = new Piece(PieceType.Cannon, PieceSide.Red);
            board[6, 0] = new Piece(PieceType.Pawn, PieceSide.Red);
            board[6, 2] = new Piece(PieceType.Pawn, PieceSide.Red);
            board[6, 4] = new Piece(PieceType.Pawn, PieceSide.Red);
            board[6, 6] = new Piece(PieceType.Pawn, PieceSide.Red);
            board[6, 8] = new Piece(PieceType.Pawn, PieceSide.Red);

            AddSystemLog("遊戲開始：紅方先行。請點選紅方棋子開始下棋。");
            UpdateStatus("紅方先行：請點選棋子");
            PlayVoicePrompt("game_start.wav", "遊戲開始。紅方先行，請點選棋子。 ");
            boardPanel.Invalidate();
        }

        private void BoardPanel_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            DrawBoard(g);
            DrawPieces(g);
            DrawLegalHints(g);
        }

        private void DrawBoard(Graphics g)
        {
            using (Pen boardPen = new Pen(Color.FromArgb(88, 48, 20), 2))
            using (Pen palacePen = new Pen(Color.FromArgb(88, 48, 20), 2))
            using (SolidBrush riverBrush = new SolidBrush(Color.FromArgb(88, 48, 20)))
            using (Font riverFont = new Font("Microsoft JhengHei", 28F, FontStyle.Bold))
            using (Font titleFont = new Font("Microsoft JhengHei", 18F, FontStyle.Bold))
            {
                // 標題
                g.DrawString("雙人象棋", titleFont, riverBrush, 375, 18);

                // 橫線
                for (int row = 0; row < Rows; row++)
                {
                    g.DrawLine(boardPen, X(0), Y(row), X(8), Y(row));
                }

                // 直線：中間留出楚河漢界
                for (int col = 0; col < Cols; col++)
                {
                    if (col == 0 || col == 8)
                    {
                        g.DrawLine(boardPen, X(col), Y(0), X(col), Y(9));
                    }
                    else
                    {
                        g.DrawLine(boardPen, X(col), Y(0), X(col), Y(4));
                        g.DrawLine(boardPen, X(col), Y(5), X(col), Y(9));
                    }
                }

                // 九宮格斜線
                g.DrawLine(palacePen, X(3), Y(0), X(5), Y(2));
                g.DrawLine(palacePen, X(5), Y(0), X(3), Y(2));
                g.DrawLine(palacePen, X(3), Y(7), X(5), Y(9));
                g.DrawLine(palacePen, X(5), Y(7), X(3), Y(9));

                // 楚河漢界
                g.DrawString("楚河", riverFont, riverBrush, X(1) - 5, Y(4) + 10);
                g.DrawString("漢界", riverFont, riverBrush, X(5) - 5, Y(4) + 10);

                DrawPositionMarkers(g, boardPen);
            }
        }

        private void DrawPositionMarkers(Graphics g, Pen pen)
        {
            int[,] points =
            {
                {2, 1}, {2, 7}, {7, 1}, {7, 7},
                {3, 0}, {3, 2}, {3, 4}, {3, 6}, {3, 8},
                {6, 0}, {6, 2}, {6, 4}, {6, 6}, {6, 8}
            };

            for (int i = 0; i < points.GetLength(0); i++)
            {
                int row = points[i, 0];
                int col = points[i, 1];
                DrawMarker(g, pen, X(col), Y(row));
            }
        }

        private void DrawMarker(Graphics g, Pen pen, int cx, int cy)
        {
            int d = 12;
            int gap = 7;
            g.DrawLine(pen, cx - gap - d, cy - gap, cx - gap, cy - gap);
            g.DrawLine(pen, cx - gap, cy - gap - d, cx - gap, cy - gap);
            g.DrawLine(pen, cx + gap, cy - gap, cx + gap + d, cy - gap);
            g.DrawLine(pen, cx + gap, cy - gap - d, cx + gap, cy - gap);
            g.DrawLine(pen, cx - gap - d, cy + gap, cx - gap, cy + gap);
            g.DrawLine(pen, cx - gap, cy + gap, cx - gap, cy + gap + d);
            g.DrawLine(pen, cx + gap, cy + gap, cx + gap + d, cy + gap);
            g.DrawLine(pen, cx + gap, cy + gap, cx + gap, cy + gap + d);
        }

        private void DrawLegalHints(Graphics g)
        {
            // v12：只顯示玩家目前可以點選移動的位置。
            // 綠色圓點：可以移動到空格；綠色外框：可以吃子。
            // 不再顯示橘色「危險提示」，避免提前告訴玩家這步會輸。
            Piece selectedPiece = null;
            if (InBounds(selectedRow, selectedCol))
            {
                selectedPiece = board[selectedRow, selectedCol];
            }

            using (SolidBrush moveBrush = new SolidBrush(Color.FromArgb(125, 40, 150, 70)))
            using (Pen movePen = new Pen(Color.FromArgb(230, 25, 130, 55), 4))
            using (Pen capturePen = new Pen(Color.FromArgb(245, 25, 150, 55), 5))
            using (SolidBrush blockedBrush = new SolidBrush(Color.FromArgb(95, 255, 150, 40)))
            using (Pen blockedPen = new Pen(Color.FromArgb(230, 215, 95, 20), 3))
            {
                foreach (Point p in legalHints)
                {
                    int cx = X(p.X);
                    int cy = Y(p.Y);
                    bool isCaptureTarget = selectedPiece != null && board[p.Y, p.X] != null && board[p.Y, p.X].Side != selectedPiece.Side;

                    if (isCaptureTarget)
                    {
                        g.DrawEllipse(capturePen, cx - 43, cy - 43, 86, 86);
                    }
                    else
                    {
                        g.FillEllipse(moveBrush, cx - 18, cy - 18, 36, 36);
                        g.DrawEllipse(movePen, cx - 18, cy - 18, 36, 36);
                    }
                }
            }
        }

        private void DrawPieces(Graphics g)
        {
            for (int row = 0; row < Rows; row++)
            {
                for (int col = 0; col < Cols; col++)
                {
                    Piece piece = board[row, col];
                    if (piece == null) continue;

                    int cx = X(col);
                    int cy = Y(row);

                    if (row == selectedRow && col == selectedCol)
                    {
                        using (SolidBrush selectedBrush = new SolidBrush(Color.FromArgb(120, 255, 235, 80)))
                        using (Pen selectedPen = new Pen(Color.Goldenrod, 4))
                        {
                            g.FillEllipse(selectedBrush, cx - 45, cy - 45, 90, 90);
                            g.DrawEllipse(selectedPen, cx - 45, cy - 45, 90, 90);
                        }
                    }

                    g.DrawImage(piece.Image, cx - PieceSize / 2, cy - PieceSize / 2, PieceSize, PieceSize);
                }
            }
        }

        private void BoardPanel_MouseClick(object sender, MouseEventArgs e)
        {
            if (gameOver) return;

            int row, col;
            if (!MouseToBoard(e.Location, out row, out col))
            {
                return;
            }

            Piece clickedPiece = board[row, col];

            if (selectedRow == -1)
            {
                if (clickedPiece != null && clickedPiece.Side == currentTurn)
                {
                    SelectPiece(row, col);
                }
                else
                {
                    UpdateStatus(GetTurnText() + "：請選擇自己的棋子");
                    PlayVoicePrompt("choose_own_piece.wav", "請選擇自己的棋子。 ");
                }
            }
            else
            {
                if (row == selectedRow && col == selectedCol)
                {
                    ClearSelection();
                    UpdateStatus(GetTurnText() + "：已取消選取");
                    PlayVoicePrompt("cancel_select.wav", "已取消選取。 ");
                }
                else if (clickedPiece != null && clickedPiece.Side == currentTurn)
                {
                    SelectPiece(row, col);
                }
                else
                {
                    TryMove(selectedRow, selectedCol, row, col);
                }
            }

            boardPanel.Invalidate();
        }

        private void SelectPiece(int row, int col)
        {
            selectedRow = row;
            selectedCol = col;
            legalHints.Clear();
            unsafeBasicHints.Clear();

            int basicMoveCount = 0;
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Cols; c++)
                {
                    if (!IsBasicDestinationAvailable(row, col, r, c))
                    {
                        continue;
                    }

                    basicMoveCount++;
                    // v13：只要符合棋子基本走法就顯示為可走。
                    // 將 / 帥被攻擊不會結束遊戲，只有吃掉對方將 / 帥才會獲勝。
                    legalHints.Add(new Point(c, r));
                }
            }

            Piece selectedPiece = board[row, col];
            if (legalHints.Count > 0)
            {
                UpdateStatus(GetTurnText() + "：已選擇" + GetPieceText(selectedPiece) + "，綠色位置可以移動，綠色外框可吃子");
                PlayVoicePrompt("piece_selected.wav", GetTurnText() + "，選擇" + GetPieceText(selectedPiece) + "。 ");
            }
            else
            {
                UpdateStatus(GetTurnText() + "：" + GetPieceText(selectedPiece) + "目前沒有可走位置");
                PlayVoicePrompt("invalid_move.wav", GetSideText(selectedPiece.Side) + GetPieceText(selectedPiece) + "目前沒有可走位置。 ");
            }
        }

        private void ClearSelection()
        {
            selectedRow = -1;
            selectedCol = -1;
            legalHints.Clear();
            unsafeBasicHints.Clear();
        }

        private void TryMove(int fromRow, int fromCol, int toRow, int toCol)
        {
            string invalidReason;
            if (!TryGetValidMoveOrReason(fromRow, fromCol, toRow, toCol, out invalidReason))
            {
                UpdateStatus(invalidReason);
                PlayVoicePrompt("invalid_move.wav", invalidReason + "。 ");
                ClearSelection();
                SystemSounds.Beep.Play();
                return;
            }

            Piece target = board[toRow, toCol];
            Piece movingPiece = board[fromRow, fromCol];

            board[toRow, toCol] = movingPiece;
            board[fromRow, fromCol] = null;
            ClearSelection();

            bool isWinningMove = target != null && target.Type == PieceType.King;
            AddMoveLog(movingPiece.Side, movingPiece, fromRow, fromCol, toRow, toCol, target, isWinningMove);

            if (target != null && target.Type == PieceType.King)
            {
                EndGame(currentTurn, GetSideText(currentTurn) + "吃掉對方主帥，獲勝！");
                return;
            }

            if (target == null)
            {
                PlayMoveSound();
                PlayVoicePrompt(movingPiece.Side == PieceSide.Red ? "red_move.wav" : "black_move.wav", GetSideText(movingPiece.Side) + GetPieceText(movingPiece) + "，已移動。 ");
            }
            else
            {
                PlayCaptureSound();
                PlayVoicePrompt(movingPiece.Side == PieceSide.Red ? "red_capture.wav" : "black_capture.wav", GetSideText(movingPiece.Side) + GetPieceText(movingPiece) + "，吃掉" + GetSideText(target.Side) + GetPieceText(target) + "。 ");
            }

            // v13：將 / 帥被攻擊時不結束遊戲，也不提示誰會輸。
            // 勝負只在「實際吃掉對方將 / 帥」時判定。
            currentTurn = Opposite(currentTurn);
            UpdateStatus(GetTurnText() + "：請點選棋子");
            PlayVoicePrompt(currentTurn == PieceSide.Red ? "red_turn.wav" : "black_turn.wav", "輪到" + GetTurnText() + "下棋。 ");
        }

        private bool TryGetValidMoveOrReason(int fromRow, int fromCol, int toRow, int toCol, out string reason)
        {
            reason = "不合法走法，請重新選擇";

            if (!InBounds(fromRow, fromCol) || !InBounds(toRow, toCol))
            {
                reason = "目標位置超出棋盤範圍";
                return false;
            }

            Piece piece = board[fromRow, fromCol];
            if (piece == null)
            {
                reason = "請先選擇要移動的棋子";
                return false;
            }

            if (fromRow == toRow && fromCol == toCol)
            {
                reason = "已取消選取";
                return false;
            }

            Piece target = board[toRow, toCol];
            if (target != null && target.Side == piece.Side)
            {
                reason = "目標位置是自己的棋子，不能移動到這裡";
                return false;
            }

            if (!IsBasicMoveValid(fromRow, fromCol, toRow, toCol))
            {
                reason = GetPieceText(piece) + "不能這樣走，請參考綠色提示位置";
                return false;
            }

            // v13：只檢查棋子本身的基本走法與是否撞到自己的棋子。
            // 將 / 帥被攻擊不會造成遊戲結束，只有吃掉對方將 / 帥才會獲勝。
            reason = "";
            return true;
        }

        private bool IsBasicDestinationAvailable(int fromRow, int fromCol, int toRow, int toCol)
        {
            if (!InBounds(fromRow, fromCol) || !InBounds(toRow, toCol)) return false;
            if (fromRow == toRow && fromCol == toCol) return false;

            Piece piece = board[fromRow, fromCol];
            if (piece == null) return false;

            Piece target = board[toRow, toCol];
            if (target != null && target.Side == piece.Side) return false;

            return IsBasicMoveValid(fromRow, fromCol, toRow, toCol);
        }

        private bool IsValidMove(int fromRow, int fromCol, int toRow, int toCol)
        {
            if (!InBounds(fromRow, fromCol) || !InBounds(toRow, toCol)) return false;
            if (fromRow == toRow && fromCol == toCol) return false;

            Piece piece = board[fromRow, fromCol];
            if (piece == null) return false;

            Piece target = board[toRow, toCol];
            if (target != null && target.Side == piece.Side) return false;

            return IsBasicMoveValid(fromRow, fromCol, toRow, toCol);
        }

        private bool IsBasicMoveValid(int fromRow, int fromCol, int toRow, int toCol)
        {
            Piece piece = board[fromRow, fromCol];
            if (piece == null) return false;

            int dr = toRow - fromRow;
            int dc = toCol - fromCol;
            int absR = Math.Abs(dr);
            int absC = Math.Abs(dc);

            switch (piece.Type)
            {
                case PieceType.Rook:
                    return (fromRow == toRow || fromCol == toCol) && CountPiecesBetween(fromRow, fromCol, toRow, toCol) == 0;

                case PieceType.Horse:
                    if (!((absR == 2 && absC == 1) || (absR == 1 && absC == 2))) return false;
                    if (absR == 2)
                        return board[fromRow + dr / 2, fromCol] == null;
                    else
                        return board[fromRow, fromCol + dc / 2] == null;

                case PieceType.Cannon:
                    if (!(fromRow == toRow || fromCol == toCol)) return false;
                    int between = CountPiecesBetween(fromRow, fromCol, toRow, toCol);
                    if (board[toRow, toCol] == null)
                        return between == 0;
                    else
                        return between == 1;

                case PieceType.King:
                    // 一般走法：只能在九宮格內上下左右一步
                    if (IsInsidePalace(piece.Side, toRow, toCol) && absR + absC == 1)
                        return true;

                    // 特殊走法：將帥在同一線且中間無子，可視為直接攻擊
                    if (board[toRow, toCol] != null && board[toRow, toCol].Type == PieceType.King && fromCol == toCol)
                        return CountPiecesBetween(fromRow, fromCol, toRow, toCol) == 0;

                    return false;

                case PieceType.Guard:
                    return IsInsidePalace(piece.Side, toRow, toCol) && absR == 1 && absC == 1;

                case PieceType.Elephant:
                    if (!(absR == 2 && absC == 2)) return false;
                    if (piece.Side == PieceSide.Red && toRow < 5) return false;    // 紅相不可過河
                    if (piece.Side == PieceSide.Black && toRow > 4) return false;  // 黑象不可過河
                    return board[fromRow + dr / 2, fromCol + dc / 2] == null;

                case PieceType.Pawn:
                    if (piece.Side == PieceSide.Red)
                    {
                        bool crossedRiver = fromRow <= 4;
                        if (!crossedRiver)
                            return dr == -1 && dc == 0;
                        else
                            return (dr == -1 && dc == 0) || (dr == 0 && absC == 1);
                    }
                    else
                    {
                        bool crossedRiver = fromRow >= 5;
                        if (!crossedRiver)
                            return dr == 1 && dc == 0;
                        else
                            return (dr == 1 && dc == 0) || (dr == 0 && absC == 1);
                    }
            }

            return false;
        }

        private bool IsCapturingEnemyKing(int fromRow, int fromCol, int toRow, int toCol)
        {
            if (!InBounds(fromRow, fromCol) || !InBounds(toRow, toCol)) return false;

            Piece piece = board[fromRow, fromCol];
            Piece target = board[toRow, toCol];

            return piece != null &&
                   target != null &&
                   target.Side != piece.Side &&
                   target.Type == PieceType.King &&
                   IsBasicMoveValid(fromRow, fromCol, toRow, toCol);
        }

        private bool HasAnyLegalMove(PieceSide side)
        {
            for (int fromRow = 0; fromRow < Rows; fromRow++)
            {
                for (int fromCol = 0; fromCol < Cols; fromCol++)
                {
                    Piece piece = board[fromRow, fromCol];
                    if (piece == null || piece.Side != side) continue;

                    for (int toRow = 0; toRow < Rows; toRow++)
                    {
                        for (int toCol = 0; toCol < Cols; toCol++)
                        {
                            if (IsValidMove(fromRow, fromCol, toRow, toCol))
                            {
                                return true;
                            }
                        }
                    }
                }
            }

            return false;
        }

        private void EndGame(PieceSide winner, string resultText)
        {
            gameOver = true;
            ClearSelection();
            AddSystemLog("遊戲結束：" + resultText);
            PlayWinSound();
            PlayVoicePrompt(winner == PieceSide.Red ? "red_win.wav" : "black_win.wav", GetSideText(winner) + "獲勝，遊戲結束。 ");
            UpdateStatus(GetSideText(winner) + "獲勝！按「重新開始」可再玩一次");
            boardPanel.Invalidate();
            MessageBox.Show(resultText, "遊戲結束", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private bool IsKingSafeAfterMove(PieceSide side, int fromRow, int fromCol, int toRow, int toCol)
        {
            Piece moving = board[fromRow, fromCol];
            Piece captured = board[toRow, toCol];

            board[toRow, toCol] = moving;
            board[fromRow, fromCol] = null;

            bool safe = !IsInCheck(side);

            board[fromRow, fromCol] = moving;
            board[toRow, toCol] = captured;

            return safe;
        }

        private bool IsInCheck(PieceSide side)
        {
            int kingRow, kingCol;
            if (!FindKing(side, out kingRow, out kingCol)) return true;

            PieceSide enemy = Opposite(side);

            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Cols; c++)
                {
                    Piece p = board[r, c];
                    if (p == null || p.Side != enemy) continue;

                    if (p.Type == PieceType.King)
                    {
                        if (c == kingCol && CountPiecesBetween(r, c, kingRow, kingCol) == 0)
                            return true;
                    }

                    if (IsBasicMoveValid(r, c, kingRow, kingCol))
                        return true;
                }
            }

            return false;
        }

        private bool FindKing(PieceSide side, out int row, out int col)
        {
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Cols; c++)
                {
                    Piece p = board[r, c];
                    if (p != null && p.Side == side && p.Type == PieceType.King)
                    {
                        row = r;
                        col = c;
                        return true;
                    }
                }
            }

            row = -1;
            col = -1;
            return false;
        }

        private int CountPiecesBetween(int fromRow, int fromCol, int toRow, int toCol)
        {
            int count = 0;

            if (fromRow == toRow)
            {
                int start = Math.Min(fromCol, toCol) + 1;
                int end = Math.Max(fromCol, toCol);
                for (int c = start; c < end; c++)
                {
                    if (board[fromRow, c] != null) count++;
                }
            }
            else if (fromCol == toCol)
            {
                int start = Math.Min(fromRow, toRow) + 1;
                int end = Math.Max(fromRow, toRow);
                for (int r = start; r < end; r++)
                {
                    if (board[r, fromCol] != null) count++;
                }
            }
            else
            {
                return -1;
            }

            return count;
        }

        private bool IsInsidePalace(PieceSide side, int row, int col)
        {
            if (col < 3 || col > 5) return false;

            if (side == PieceSide.Black)
                return row >= 0 && row <= 2;
            else
                return row >= 7 && row <= 9;
        }

        private bool InBounds(int row, int col)
        {
            return row >= 0 && row < Rows && col >= 0 && col < Cols;
        }

        private bool MouseToBoard(Point mouse, out int row, out int col)
        {
            col = (int)Math.Round((mouse.X - MarginX) / (double)CellSize);
            row = (int)Math.Round((mouse.Y - MarginY) / (double)CellSize);

            if (!InBounds(row, col)) return false;

            int dx = Math.Abs(mouse.X - X(col));
            int dy = Math.Abs(mouse.Y - Y(row));

            return dx <= CellSize / 2 && dy <= CellSize / 2;
        }

        private int X(int col)
        {
            return MarginX + col * CellSize;
        }

        private int Y(int row)
        {
            return MarginY + row * CellSize;
        }

        private PieceSide Opposite(PieceSide side)
        {
            return side == PieceSide.Red ? PieceSide.Black : PieceSide.Red;
        }

        private string GetSideText(PieceSide side)
        {
            return side == PieceSide.Red ? "紅方" : "黑方";
        }

        private string GetTurnText()
        {
            return GetSideText(currentTurn);
        }

        private string GetPieceText(Piece piece)
        {
            if (piece == null) return "";

            if (piece.Side == PieceSide.Red)
            {
                switch (piece.Type)
                {
                    case PieceType.King: return "帥";
                    case PieceType.Guard: return "仕";
                    case PieceType.Elephant: return "相";
                    case PieceType.Rook: return "車";
                    case PieceType.Horse: return "馬";
                    case PieceType.Cannon: return "炮";
                    case PieceType.Pawn: return "兵";
                }
            }
            else
            {
                switch (piece.Type)
                {
                    case PieceType.King: return "將";
                    case PieceType.Guard: return "士";
                    case PieceType.Elephant: return "象";
                    case PieceType.Rook: return "車";
                    case PieceType.Horse: return "馬";
                    case PieceType.Cannon: return "砲";
                    case PieceType.Pawn: return "卒";
                }
            }

            return "棋子";
        }

        private void AddSystemLog(string text)
        {
            if (moveLogPanel == null) return;

            Panel card = new Panel();
            card.Width = GetLogCardWidth();
            card.Height = 68;
            card.Margin = new Padding(0, 0, 0, 10);
            card.BackColor = Color.FromArgb(255, 250, 235);

            Label stripe = new Label();
            stripe.Dock = DockStyle.Left;
            stripe.Width = 8;
            stripe.BackColor = Color.FromArgb(120, 85, 50);
            card.Controls.Add(stripe);

            Label label = new Label();
            label.Dock = DockStyle.Fill;
            label.Padding = new Padding(12, 8, 8, 8);
            label.Text = text;
            label.Font = new Font("Microsoft JhengHei", 10.5F, FontStyle.Bold);
            label.ForeColor = Color.FromArgb(75, 45, 25);
            label.TextAlign = ContentAlignment.MiddleLeft;
            card.Controls.Add(label);
            label.BringToFront();

            moveLogPanel.Controls.Add(card);
            moveLogPanel.ScrollControlIntoView(card);
        }

        private void AddMoveLog(PieceSide side, Piece movingPiece, int fromRow, int fromCol, int toRow, int toCol, Piece capturedPiece, bool isWinningMove)
        {
            if (moveLogPanel == null || movingPiece == null) return;

            moveNumber++;

            string actionText;
            if (capturedPiece == null)
            {
                actionText = "一般移動";
            }
            else
            {
                actionText = "吃掉 " + GetSideText(capturedPiece.Side) + GetPieceText(capturedPiece);
            }

            if (isWinningMove)
            {
                actionText += "，遊戲結束";
            }

            string text = "第 " + moveNumber + " 步  " + GetSideText(side) + " " + GetPieceText(movingPiece) + Environment.NewLine +
                          FormatBoardPosition(fromRow, fromCol) + " → " + FormatBoardPosition(toRow, toCol) + Environment.NewLine +
                          actionText;

            Panel card = new Panel();
            card.Width = GetLogCardWidth();
            card.Height = isWinningMove ? 104 : 92;
            card.Margin = new Padding(0, 0, 0, 10);
            card.BackColor = side == PieceSide.Red ? Color.FromArgb(255, 235, 235) : Color.FromArgb(45, 45, 45);

            Label stripe = new Label();
            stripe.Dock = DockStyle.Left;
            stripe.Width = 8;
            stripe.BackColor = side == PieceSide.Red ? Color.Firebrick : Color.Black;
            card.Controls.Add(stripe);

            Label label = new Label();
            label.Dock = DockStyle.Fill;
            label.Padding = new Padding(12, 8, 8, 8);
            label.Text = text;
            label.Font = new Font("Microsoft JhengHei", 10.5F, FontStyle.Bold);
            label.ForeColor = side == PieceSide.Red ? Color.Firebrick : Color.White;
            label.TextAlign = ContentAlignment.MiddleLeft;
            card.Controls.Add(label);
            label.BringToFront();

            moveLogPanel.Controls.Add(card);
            moveLogPanel.ScrollControlIntoView(card);
        }

        private string FormatBoardPosition(int row, int col)
        {
            return "第" + (row + 1) + "列第" + (col + 1) + "欄";
        }

        private int GetLogCardWidth()
        {
            if (moveLogPanel == null) return 295;
            return Math.Max(260, moveLogPanel.ClientSize.Width - 28);
        }

        private void ResizeLogCards()
        {
            if (moveLogPanel == null) return;

            int width = GetLogCardWidth();
            foreach (Control control in moveLogPanel.Controls)
            {
                control.Width = width;
            }
        }

        private void PlayVoicePrompt(string fileName, string fallbackText)
        {
            if (!voiceEnabled) return;

            string voiceKey = GetVoicePromptKey(fileName, fallbackText);
            if (!TryRegisterVoicePrompt(voiceKey)) return;

            Task.Run(delegate
            {
                try
                {
                    lock (speechLock)
                    {
                        // v6：優先使用系統自然語音。
                        // 這比固定 wav 檔更順，也能依照實際移動內容播報，例如「紅方車，吃掉黑方卒」。
                        if (preferNaturalSystemVoice && SpeakWithSapi(fallbackText))
                        {
                            return;
                        }

                        string voicePath = GetVoiceFilePath(fileName);

                        if (!string.IsNullOrEmpty(voicePath))
                        {
                            using (SoundPlayer player = new SoundPlayer(voicePath))
                            {
                                player.Load();
                                player.PlaySync();
                            }
                        }
                    }
                }
                catch
                {
                    // 若語音功能無法使用，會自動略過，不影響遊戲執行。
                }
                finally
                {
                    FinishVoicePrompt(voiceKey);
                }
            });
        }

        private string GetVoicePromptKey(string fileName, string fallbackText)
        {
            string key = string.IsNullOrWhiteSpace(fallbackText) ? fileName : fallbackText;
            if (key == null) key = "";
            return key.Trim();
        }

        private bool TryRegisterVoicePrompt(string voiceKey)
        {
            if (string.IsNullOrWhiteSpace(voiceKey)) return false;

            lock (voiceStateLock)
            {
                DateTime now = DateTime.Now;

                // 同一句話已經在播放或排隊中，就不要再次加入。
                if (activeVoicePrompts.Contains(voiceKey))
                {
                    return false;
                }

                // 同一句話剛播完也暫時略過，避免快速連點時一直重複。
                DateTime lastTime;
                if (lastVoicePromptTimes.TryGetValue(voiceKey, out lastTime) &&
                    (now - lastTime).TotalMilliseconds < SameVoiceCooldownMilliseconds)
                {
                    return false;
                }

                activeVoicePrompts.Add(voiceKey);
                return true;
            }
        }

        private void FinishVoicePrompt(string voiceKey)
        {
            if (string.IsNullOrWhiteSpace(voiceKey)) return;

            lock (voiceStateLock)
            {
                activeVoicePrompts.Remove(voiceKey);
                lastVoicePromptTimes[voiceKey] = DateTime.Now;
            }
        }

        private void ClearVoicePromptState()
        {
            lock (voiceStateLock)
            {
                activeVoicePrompts.Clear();
                lastVoicePromptTimes.Clear();
            }
        }

        private string GetVoiceFilePath(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return null;

            string[] possiblePaths =
            {
                Path.Combine(Application.StartupPath, "Voice", fileName),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Voice", fileName),
                Path.GetFullPath(Path.Combine(Application.StartupPath, "..", "..", "..", "Voice", fileName))
            };

            foreach (string path in possiblePaths)
            {
                if (File.Exists(path)) return path;
            }

            return null;
        }

        private void SpeakAsync(string text)
        {
            if (!voiceEnabled || string.IsNullOrWhiteSpace(text)) return;

            Task.Run(delegate
            {
                try
                {
                    lock (speechLock)
                    {
                        SpeakWithSapi(text);
                    }
                }
                catch
                {
                    // 部分電腦若未啟用 SAPI，語音會自動略過，不影響遊戲執行。
                }
            });
        }

        private bool SpeakWithSapi(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;

            Type sapiType = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (sapiType == null) return false;

            object voice = Activator.CreateInstance(sapiType);
            if (voice == null) return false;

            try
            {
                TrySelectChineseVoice(sapiType, voice);

                // Rate 範圍通常為 -10 到 10。-1 會比預設慢一點，聽起來比較穩定、不會太趕。
                sapiType.InvokeMember("Rate", BindingFlags.SetProperty, null, voice, new object[] { -1 });
                sapiType.InvokeMember("Volume", BindingFlags.SetProperty, null, voice, new object[] { 100 });
                sapiType.InvokeMember("Speak", BindingFlags.InvokeMethod, null, voice, new object[] { text });
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (Marshal.IsComObject(voice))
                {
                    Marshal.ReleaseComObject(voice);
                }
            }
        }

        private void TrySelectChineseVoice(Type sapiType, object voice)
        {
            object voices = null;

            try
            {
                voices = sapiType.InvokeMember("GetVoices", BindingFlags.InvokeMethod, null, voice, new object[] { "", "" });
                if (voices == null) return;

                Type voicesType = voices.GetType();
                int count = Convert.ToInt32(voicesType.InvokeMember("Count", BindingFlags.GetProperty, null, voices, null));

                for (int i = 0; i < count; i++)
                {
                    object token = null;

                    try
                    {
                        token = voicesType.InvokeMember("Item", BindingFlags.InvokeMethod, null, voices, new object[] { i });
                        if (token == null) continue;

                        string description = Convert.ToString(token.GetType().InvokeMember("GetDescription", BindingFlags.InvokeMethod, null, token, new object[] { 0 }));
                        string lower = description == null ? "" : description.ToLowerInvariant();

                        // 常見中文語音關鍵字：Chinese、Mandarin、Taiwan、Huihui、Hanhan、Yating、Zira 等。
                        // 找得到中文語音就優先使用，找不到則保留系統預設語音。
                        if (lower.Contains("chinese") || lower.Contains("mandarin") ||
                            lower.Contains("taiwan") || lower.Contains("huihui") ||
                            lower.Contains("hanhan") || lower.Contains("yating") ||
                            lower.Contains("zh-"))
                        {
                            sapiType.InvokeMember("Voice", BindingFlags.SetProperty, null, voice, new object[] { token });
                            return;
                        }
                    }
                    catch
                    {
                        // 找某個 voice token 失敗時略過。
                    }
                    finally
                    {
                        if (token != null && Marshal.IsComObject(token))
                        {
                            Marshal.ReleaseComObject(token);
                        }
                    }
                }
            }
            catch
            {
                // 無法列出語音時，使用系統預設語音。
            }
            finally
            {
                if (voices != null && Marshal.IsComObject(voices))
                {
                    Marshal.ReleaseComObject(voices);
                }
            }
        }

        private void UpdateStatus(string text)
        {
            statusLabel.Text = text;
        }

        private void PlayMoveSound()
        {
            SystemSounds.Asterisk.Play();
        }

        private void PlayCaptureSound()
        {
            SystemSounds.Exclamation.Play();
        }

        private void PlayWinSound()
        {
            SystemSounds.Hand.Play();
        }
    }
}
