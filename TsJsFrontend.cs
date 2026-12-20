using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

public sealed class TsJsFrontend : IVireLanguageFrontend
{
    public string Name { get { return "typescript"; } }

    public bool Matches(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        string norm = path.Replace('\\', '/');
        if (norm.EndsWith(".d.ts", StringComparison.OrdinalIgnoreCase)) return false;
        string ext = Path.GetExtension(norm);
        if (ext.Equals(".ts", StringComparison.OrdinalIgnoreCase)) return true;
        if (ext.Equals(".js", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public string Lower(string source, string path)
    {
        return new Compiler(source ?? "", path ?? "module").Compile();
    }

    sealed class Compiler
    {
        readonly string source;
        readonly string file;
        readonly string prefix;
        List<Tok> tokens;
        int p;
        int depth;
        int lastLine;
        readonly List<Node> top = new List<Node>();
        readonly List<Node> imports = new List<Node>();
        readonly List<Node> exports = new List<Node>();
        readonly Dictionary<string, Ty> types = new Dictionary<string, Ty>();
        Scope scope;
        int loopDepth;
        int temps;

        public Compiler(string source, string file)
        {
            this.source = source;
            this.file = file;
            prefix = Sanitize(file) + "__";
        }

        public string Compile()
        {
            if (source.Length > 1000000) Fail(1, 1, "that file is too large to compile");
            string shown = file.Replace('\\', '/');
            if (shown.EndsWith(".d.ts", StringComparison.OrdinalIgnoreCase))
                Fail(1, 1, "declaration files are not compiled");
            tokens = new Scanner(source, file).Scan();
            if (tokens.Count > 100000) Fail(1, 1, "too many tokens");
            ParseProgram();
            Check();
            return Emit();
        }

        static string Sanitize(string path)
        {
            string text = (path ?? "module").Replace('\\', '/');
            int slash = text.LastIndexOf('/');
            string leaf = slash >= 0 ? text.Substring(slash + 1) : text;
            int dot = leaf.LastIndexOf('.');
            if (dot > 0) leaf = leaf.Substring(0, dot);
            StringBuilder buf = new StringBuilder();
            for (int i = 0; i < leaf.Length; i++)
            {
                char ch = leaf[i];
                if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == '_')
                    buf.Append(ch);
                else buf.Append('_');
            }
            if (buf.Length == 0) buf.Append("mod");
            if (buf[0] >= '0' && buf[0] <= '9') buf.Insert(0, 'm');
            return buf.ToString();
        }

        void Fail(int line, int col, string message)
        {
            throw new VireError(file.Replace('\\', '/') + ":" + line + ":" + col + ": " + message, line, col);
        }

        void Fail(Tok tok, string message)
        {
            if (tok == null) Fail(1, 1, message);
            else Fail(tok.Line, tok.Col, message);
        }

        void Fail(Node node, string message)
        {
            if (node == null) Fail(1, 1, message);
            else Fail(node.Line, node.Col, message);
        }

        Tok Peek() { return tokens[p]; }

        Tok Next()
        {
            Tok tok = tokens[p];
            if (tok.Kind != "eof")
            {
                p++;
                lastLine = tok.Line;
            }
            return tok;
        }

        bool IsOp(string text)
        {
            Tok tok = Peek();
            return tok.Kind == "op" && tok.Text == text;
        }

        bool IsKind(string kind) { return Peek().Kind == kind; }

        bool IsIdent(string text)
        {
            Tok tok = Peek();
            return tok.Kind == "ident" && tok.Text == text;
        }

        void Enter()
        {
            depth++;
            if (depth > 256) Fail(Peek(), "nested too deeply");
        }

        void Leave() { depth--; }

        void Expect(string kind, string what)
        {
            if (Peek().Kind != kind && !(kind.Length > 0 && IsOp(kind)))
                Fail(Peek(), "expected " + what + ", found " + Shown(Peek()));
            Next();
        }

        static string Shown(Tok tok)
        {
            if (tok.Kind == "op") return tok.Text;
            if (tok.Kind == "ident") return tok.Text;
            if (tok.Kind == "eof") return "end of file";
            return tok.Kind;
        }

        void ExpectSemi()
        {
            if (IsOp(";")) { Next(); return; }
            if (IsKind("}") || IsKind("eof")) return;
            if (Peek().Line > lastLine) return;
            Fail(Peek(), "expected a semicolon");
        }

        void ParseProgram()
        {
            while (!IsKind("eof"))
            {
                if (IsKind("import")) imports.Add(ParseImport());
                else if (IsKind("export")) ParseExport();
                else if (IsKind("function")) top.Add(ParseFunction(false, true));
                else if (IsKind("const") || IsKind("let")) top.Add(ParseVar(false, true));
                else if (IsKind("interface")) ParseInterface(false);
                else if (IsKind("type") || IsIdent("type")) ParseTypeAlias(false);
                else if (IsKind("declare") || IsKind("namespace") || IsKind("module") || IsKind("enum") || IsKind("class"))
                    Fail(Peek(), Shown(Peek()) + " is not in the TypeScript subset");
                else Fail(Peek(), "expected a declaration, found " + Shown(Peek()));
            }
        }

        Node ParseImport()
        {
            Tok start = Next();
            Node node = Node.At("import", start);
            node.Nodes = new List<Node>();
            bool typeOnly = false;
            if (IsIdent("type"))
            {
                typeOnly = true;
                Next();
            }
            if (IsKind("string"))
            {
                node.Text = Next().Text;
                node.Flag = typeOnly;
                CheckSpecifier(node.Text, start);
                ExpectSemi();
                return node;
            }
            if (IsOp("*") || IsKind("ident"))
                Fail(Peek(), "default and namespace imports are not in the subset; import { name } from \"./file.ts\"");
            Expect("{", "{");
            if (!IsOp("}"))
            {
                while (true)
                {
                    if (!IsKind("ident")) Fail(Peek(), "expected an imported name");
                    Tok name = Next();
                    string local = name.Text;
                    if (IsIdent("as"))
                    {
                        Next();
                        if (!IsKind("ident")) Fail(Peek(), "expected a local name");
                        local = Next().Text;
                    }
                    Node one = Node.At("importname", name);
                    one.Text = name.Text;
                    one.Alt = local;
                    node.Nodes.Add(one);
                    if (IsOp(",")) { Next(); if (IsOp("}")) break; continue; }
                    break;
                }
            }
            Expect("}", "}");
            if (!IsIdent("from")) Fail(Peek(), "expected from");
            Next();
            if (!IsKind("string")) Fail(Peek(), "expected a module path in quotes");
            node.Text = Next().Text;
            node.Flag = typeOnly;
            CheckSpecifier(node.Text, start);
            ExpectSemi();
            return node;
        }

        void CheckSpecifier(string spec, Tok at)
        {
            if (string.IsNullOrEmpty(spec)) Fail(at, "import path is empty");
            string slash = spec.Replace('\\', '/');
            if (slash.IndexOf('\\') >= 0) Fail(at, "import paths use forward slashes");
            if (slash.IndexOf(':') >= 0 || slash.StartsWith("/", StringComparison.Ordinal))
                Fail(at, "import paths stay inside the program folder");
            string[] parts = slash.Split('/');
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == "..") Fail(at, "import paths cannot use ..");
                if (parts[i] == "." && i != 0) Fail(at, "import paths cannot use .");
                if (parts[i].Length == 0 && i != 0) Fail(at, "import path is not a file");
            }
            string leaf = parts[parts.Length - 1];
            string low = leaf.ToLowerInvariant();
            if (!(low.EndsWith(".ts", StringComparison.Ordinal) || low.EndsWith(".js", StringComparison.Ordinal) || low.EndsWith(".vire", StringComparison.Ordinal)))
                Fail(at, "import a .ts, .js, or .vire file");
            if (low.EndsWith(".d.ts", StringComparison.Ordinal)) Fail(at, "declaration files are not compiled");
            string first = parts[0] == "." && parts.Length > 1 ? parts[1] : parts[0];
            if (first.Equals("data", StringComparison.OrdinalIgnoreCase) || first.Equals("site", StringComparison.OrdinalIgnoreCase))
                Fail(at, "import stays out of data and site");
        }

        static string CleanSpec(string spec)
        {
            string slash = spec.Replace('\\', '/');
            if (slash.StartsWith("./", StringComparison.Ordinal)) slash = slash.Substring(2);
            return slash;
        }

        void ParseExport()
        {
            Tok start = Next();
            if (IsKind("default")) Fail(Peek(), "default export is not in the subset; use export function or export const");
            if (IsOp("{"))
            {
                Next();
                if (IsOp("}")) Fail(start, "export list is empty");
                while (true)
                {
                    if (!IsKind("ident")) Fail(Peek(), "expected an exported name");
                    Tok name = Next();
                    Node one = Node.At("exportname", name);
                    one.Text = name.Text;
                    one.Alt = name.Text;
                    if (IsIdent("as"))
                    {
                        Next();
                        if (!IsKind("ident")) Fail(Peek(), "expected an export name");
                        one.Alt = Next().Text;
                    }
                    exports.Add(one);
                    if (IsOp(",")) { Next(); if (IsOp("}")) break; continue; }
                    break;
                }
                Expect("}", "}");
                if (IsIdent("from")) Fail(Peek(), "re-export from another file is not in the subset; import it and wrap it");
                ExpectSemi();
                return;
            }
            if (IsKind("function")) { Node fn = ParseFunction(true, true); top.Add(fn); return; }
            if (IsKind("const") || IsKind("let")) { top.Add(ParseVar(true, true)); return; }
            if (IsKind("interface")) { ParseInterface(true); return; }
            if (IsKind("type") || IsIdent("type")) { ParseTypeAlias(true); return; }
            if (IsKind("declare") || IsKind("namespace") || IsKind("module") || IsKind("enum") || IsKind("class"))
                Fail(Peek(), Shown(Peek()) + " is not in the TypeScript subset");
            Fail(Peek(), "expected a function, const, let, type, or interface after export");
        }

        Node ParseFunction(bool exported, bool named)
        {
            Tok start = Next();
            if (IsOp("*")) Fail(start, "generators are not in the subset");
            Node node = Node.At("fn", start);
            node.Flag = exported;
            node.Nodes = new List<Node>();
            node.Body = new List<Node>();
            if (named)
            {
                if (!IsKind("ident")) Fail(Peek(), "expected a function name");
                node.Text = Next().Text;
            }
            else if (IsKind("ident")) node.Text = Next().Text;
            if (IsOp("<")) Fail(Peek(), "generic functions are not in the subset");
            Expect("(", "(");
            ParseParams(node);
            Expect(")", ")");
            if (IsOp(":"))
            {
                Next();
                node.Type = ParseType();
            }
            if (!IsOp("{")) Fail(Peek(), "expected a function body");
            node.Body = ParseBlock();
            return node;
        }

        void ParseParams(Node node)
        {
            if (IsOp(")")) return;
            while (true)
            {
                if (IsOp("...")) Fail(Peek(), "rest parameters are not in the subset");
                if (!IsKind("ident")) Fail(Peek(), "expected a parameter name");
                Tok name = Next();
                Node param = Node.At("param", name);
                param.Text = name.Text;
                if (IsOp("?")) Fail(name, "optional parameters are not in the subset; use a union with null");
                if (IsOp(":"))
                {
                    Next();
                    param.Type = ParseType();
                }
                if (IsOp("=")) Fail(name, "default parameters are not in the subset");
                node.Nodes.Add(param);
                if (IsOp(",")) { Next(); if (IsOp(")")) break; continue; }
                break;
            }
        }

        List<Node> ParseBlock()
        {
            Expect("{", "{");
            Enter();
            List<Node> body = new List<Node>();
            while (!IsOp("}") && !IsKind("eof"))
            {
                if (IsOp(";")) { Next(); continue; }
                body.Add(ParseStmt());
            }
            if (!IsOp("}")) Fail(Peek(), "block is missing }");
            Next();
            Leave();
            return body;
        }

        Node ParseStmt()
        {
            if (IsOp("{"))
            {
                Tok open = Peek();
                Node block = Node.At("block", open);
                block.Body = ParseBlock();
                return block;
            }
            if (IsKind("if")) return ParseIf();
            if (IsKind("while")) return ParseWhile();
            if (IsKind("for")) return ParseFor();
            if (IsKind("do")) Fail(Peek(), "do/while is not in the subset; use while");
            if (IsKind("switch")) Fail(Peek(), "switch is not in the subset; use if / else");
            if (IsKind("return")) return ParseReturn();
            if (IsKind("break")) return ParseJump("break");
            if (IsKind("continue")) return ParseJump("continue");
            if (IsKind("try")) return ParseTry();
            if (IsKind("throw")) Fail(Peek(), "throw is not in the subset; return a value or call halt");
            if (IsKind("const") || IsKind("let")) return ParseVar(false, false);
            if (IsKind("var")) Fail(Peek(), "var is not in the subset; use let or const");
            if (IsKind("function")) Fail(Peek(), "nested functions are not in the subset; declare the function at the top level");
            if (IsKind("class")) Fail(Peek(), "classes are not in the subset");
            Tok start = Peek();
            Node expr = ParseAssign();
            if (expr.Kind != "call" && expr.Kind != "assign" && expr.Kind != "update")
                Fail(start, "this expression is not a statement");
            if (expr.Kind == "call" && expr.Text == "say")
            {
                if (expr.Nodes.Count != 1) Fail(start, "say takes one value");
                Node say = Node.At("say", start);
                say.Left = expr.Nodes[0];
                ExpectSemi();
                return say;
            }
            ExpectSemi();
            Node stmt = Node.At("expr", start);
            stmt.Left = expr;
            return stmt;
        }

        Node ParseIf()
        {
            Tok start = Next();
            Node node = Node.At("if", start);
            Expect("(", "(");
            node.Left = ParseExpr();
            Expect(")", ")");
            node.Body = OneBody(ParseStmt());
            if (IsKind("else"))
            {
                Next();
                Node other = ParseStmt();
                if (other.Kind == "if") node.Right = other;
                else node.Other = OneBody(other);
            }
            return node;
        }

        static List<Node> OneBody(Node stmt)
        {
            if (stmt.Kind == "block") return stmt.Body;
            List<Node> body = new List<Node>();
            body.Add(stmt);
            return body;
        }

        Node ParseWhile()
        {
            Tok start = Next();
            Node node = Node.At("while", start);
            Expect("(", "(");
            node.Left = ParseExpr();
            Expect(")", ")");
            node.Body = OneBody(ParseStmt());
            return node;
        }

        Node ParseFor()
        {
            Tok start = Next();
            if (IsKind("await")) Fail(start, "for await is not in the subset");
            Expect("(", "(");
            if (IsForOf())
            {
                Node node = Node.At("forof", start);
                bool mutable = true;
                if (IsKind("const") || IsKind("let"))
                {
                    mutable = IsKind("let");
                    Next();
                }
                if (!IsKind("ident")) Fail(Peek(), "expected a loop name");
                Tok name = Next();
                node.Text = name.Text;
                node.Flag = mutable;
                if (IsOp(":"))
                {
                    Next();
                    node.Type = ParseType();
                }
                if (!IsIdent("of")) Fail(Peek(), "expected of");
                Next();
                node.Left = ParseExpr();
                Expect(")", ")");
                node.Body = OneBody(ParseStmt());
                return node;
            }
            Node loop = Node.At("for", start);
            if (!IsOp(";"))
            {
                if (IsKind("const") || IsKind("let")) loop.Init = ParseVar(false, false);
                else
                {
                    loop.Init = Node.At("expr", Peek());
                    loop.Init.Left = ParseAssign();
                    ExpectSemi();
                }
            }
            else Next();
            if (!IsOp(";")) loop.Left = ParseExpr();
            Expect(";", ";");
            if (!IsOp(")")) loop.Right = ParseAssign();
            Expect(")", ")");
            loop.Body = OneBody(ParseStmt());
            return loop;
        }

        bool IsForOf()
        {
            int i = p;
            if (tokens[i].Kind == "const" || tokens[i].Kind == "let") i++;
            if (i >= tokens.Count || tokens[i].Kind != "ident") return false;
            i++;
            if (i < tokens.Count && tokens[i].Kind == "op" && tokens[i].Text == ":")
            {
                i++;
                int d = 0;
                while (i < tokens.Count)
                {
                    string k = tokens[i].Kind == "op" ? tokens[i].Text : tokens[i].Kind;
                    if (k == "(" || k == "{" || k == "[" || k == "<") d++;
                    else if (k == ")" || k == "}" || k == "]" || k == ">") d--;
                    else if (d == 0 && tokens[i].Kind == "ident" && tokens[i].Text == "of") return true;
                    else if (d <= 0 && (k == ";" || k == ")")) return false;
                    i++;
                }
                return false;
            }
            return i < tokens.Count && tokens[i].Kind == "ident" && tokens[i].Text == "of";
        }

        Node ParseReturn()
        {
            Tok start = Next();
            Node node = Node.At("return", start);
            if (IsOp(";") || IsOp("}") || IsKind("eof") || Peek().Line > start.Line)
            {
                ExpectSemi();
                return node;
            }
            node.Left = ParseExpr();
            ExpectSemi();
            return node;
        }

        Node ParseJump(string kind)
        {
            Tok start = Next();
            if (!IsOp(";") && !IsOp("}") && !IsKind("eof") && Peek().Line == start.Line)
                Fail(Peek(), "labels are not in the subset");
            ExpectSemi();
            return Node.At(kind, start);
        }

        Node ParseTry()
        {
            Tok start = Next();
            Node node = Node.At("try", start);
            if (!IsOp("{")) Fail(Peek(), "expected a try body");
            node.Body = ParseBlock();
            if (!IsKind("catch")) Fail(Peek(), "try needs a catch; finally is not in the subset");
            Next();
            if (IsOp("("))
            {
                Next();
                if (!IsKind("ident")) Fail(Peek(), "expected a catch name");
                node.Text = Next().Text;
                if (IsOp(":"))
                {
                    Next();
                    node.Type = ParseType();
                }
                Expect(")", ")");
            }
            if (IsKind("finally")) Fail(Peek(), "finally is not in the subset");
            if (!IsOp("{")) Fail(Peek(), "expected a catch body");
            node.Other = ParseBlock();
            return node;
        }

        Node ParseVar(bool exported, bool top)
        {
            Tok start = Next();
            bool mutable = start.Kind == "let";
            Node node = Node.At("var", start);
            node.Flag = exported;
            node.Flag2 = mutable;
            node.Top = top;
            node.Nodes = new List<Node>();
            while (true)
            {
                if (!IsKind("ident")) Fail(Peek(), "expected a name");
                Tok name = Next();
                Node one = Node.At("decl", name);
                one.Text = name.Text;
                one.Flag2 = mutable;
                if (IsOp(":"))
                {
                    Next();
                    one.Type = ParseType();
                }
                if (!IsOp("=")) Fail(name, "expected = and a value");
                Next();
                if (ArrowAhead() || IsKind("function"))
                {
                    if (!top) Fail(name, "nested functions are not in the subset; declare the function at the top level");
                    one.Left = ParseFnValue(exported);
                    one.Left.Text = name.Text;
                    one.Left.Flag = exported;
                }
                else one.Left = ParseAssign();
                node.Nodes.Add(one);
                if (IsOp(",")) { Next(); continue; }
                break;
            }
            ExpectSemi();
            return node;
        }

        Node ParseFnValue(bool exported)
        {
            if (IsKind("function")) return ParseFunction(exported, false);
            return ParseArrow(exported);
        }

        bool ArrowAhead()
        {
            int i = p;
            if (i < tokens.Count && tokens[i].Kind == "ident")
            {
                int j = i + 1;
                return j < tokens.Count && tokens[j].Kind == "op" && tokens[j].Text == "=>";
            }
            if (i >= tokens.Count || tokens[i].Kind != "op" || tokens[i].Text != "(") return false;
            int depth = 0;
            while (i < tokens.Count && i - p < 4000)
            {
                string k = tokens[i].Kind == "op" ? tokens[i].Text : tokens[i].Kind;
                if (k == "(" || k == "{" || k == "[" || k == "<") depth++;
                else if (k == ")" || k == "}" || k == "]" || k == ">")
                {
                    depth--;
                    if (depth == 0)
                    {
                        int j = i + 1;
                        if (j < tokens.Count && tokens[j].Kind == "op" && tokens[j].Text == ":")
                        {
                            j++;
                            int d2 = 0;
                            while (j < tokens.Count && j - i < 4000)
                            {
                                string k2 = tokens[j].Kind == "op" ? tokens[j].Text : tokens[j].Kind;
                                if (k2 == "(" || k2 == "{" || k2 == "[" || k2 == "<") d2++;
                                else if (k2 == ")" || k2 == "}" || k2 == "]" || k2 == ">") { d2--; if (d2 < 0) return false; }
                                else if (d2 == 0 && k2 == "=>") return true;
                                else if (d2 == 0 && (k2 == ";" || k2 == "," || k2 == "{")) return false;
                                j++;
                            }
                            return false;
                        }
                        return j < tokens.Count && tokens[j].Kind == "op" && tokens[j].Text == "=>";
                    }
                }
                i++;
            }
            return false;
        }

        Node ParseArrow(bool exported)
        {
            Tok start = Peek();
            Node node = Node.At("fn", start);
            node.Flag = exported;
            node.Nodes = new List<Node>();
            if (IsKind("ident"))
            {
                Tok name = Next();
                Node param = Node.At("param", name);
                param.Text = name.Text;
                node.Nodes.Add(param);
            }
            else
            {
                Expect("(", "(");
                ParseParams(node);
                Expect(")", ")");
            }
            if (IsOp(":"))
            {
                Next();
                node.Type = ParseType();
            }
            if (!IsOp("=>")) Fail(Peek(), "expected =>");
            Next();
            if (IsOp("{")) node.Body = ParseBlock();
            else
            {
                Node ret = Node.At("return", Peek());
                ret.Left = ParseExpr();
                node.Body = new List<Node>();
                node.Body.Add(ret);
            }
            return node;
        }

        Node ParseAssign()
        {
            Node left = ParseExpr();
            if (IsOp("=") || IsOp("+=") || IsOp("-=") || IsOp("*=") || IsOp("/=") || IsOp("%="))
            {
                Tok op = Next();
                if (left.Kind != "ident" && left.Kind != "index" && left.Kind != "member")
                    Fail(op, "the left side cannot be assigned");
                if (left.Kind != "ident" && left.Kind != "index" && left.Kind != "member")
                    Fail(op, "the left side cannot be assigned");
                if ((left.Kind == "index" || left.Kind == "member") && op.Text != "=")
                {
                    if (left.Kind == "index" && (left.Right.Kind != "ident" && left.Right.Kind != "num" && left.Right.Kind != "str"))
                        Fail(op, "a compound assignment index must be a name or a literal");
                    if (left.Left.Kind != "ident")
                        Fail(op, "a compound assignment target must start with a name");
                }
                Node node = Node.At("assign", op);
                node.Text = op.Text;
                node.Left = left;
                node.Right = ParseAssign();
                return node;
            }
            return left;
        }

        Node ParseExpr()
        {
            Enter();
            Node node = ParseOr();
            if (IsOp("?")) Fail(Peek(), "ternary expressions are not in the subset; use if / else");
            Leave();
            return node;
        }

        Node ParseOr()
        {
            Node node = ParseAnd();
            while (IsOp("||"))
            {
                Tok op = Next();
                node = Binary("||", node, ParseAnd(), op);
            }
            return node;
        }

        Node ParseAnd()
        {
            Node node = ParseEq();
            while (IsOp("&&"))
            {
                Tok op = Next();
                node = Binary("&&", node, ParseEq(), op);
            }
            return node;
        }

        Node ParseEq()
        {
            Node node = ParseRel();
            while (IsOp("==") || IsOp("!=") || IsOp("===") || IsOp("!=="))
            {
                Tok op = Next();
                node = Binary(op.Text, node, ParseRel(), op);
            }
            return node;
        }

        Node ParseRel()
        {
            Node node = ParseSum();
            while (IsOp("<") || IsOp(">") || IsOp("<=") || IsOp(">="))
            {
                Tok op = Next();
                node = Binary(op.Text, node, ParseSum(), op);
            }
            return node;
        }

        Node ParseSum()
        {
            Node node = ParseProd();
            while (IsOp("+") || IsOp("-"))
            {
                Tok op = Next();
                node = Binary(op.Text, node, ParseProd(), op);
            }
            return node;
        }

        Node ParseProd()
        {
            Node node = ParseUnary();
            while (IsOp("*") || IsOp("/") || IsOp("%"))
            {
                Tok op = Next();
                node = Binary(op.Text, node, ParseUnary(), op);
            }
            return node;
        }

        static Node Binary(string op, Node left, Node right, Tok at)
        {
            Node node = Node.At("bin", at);
            node.Text = op;
            node.Left = left;
            node.Right = right;
            return node;
        }

        Node ParseUnary()
        {
            if (IsOp("!") || IsOp("+") || IsOp("-"))
            {
                Tok op = Next();
                Node node = Node.At("unary", op);
                node.Text = op.Text;
                node.Left = ParseUnary();
                return node;
            }
            if (IsOp("++") || IsOp("--"))
            {
                Tok op = Next();
                Node inner = ParseUnary();
                if (inner.Kind != "ident") Fail(op, "increment only applies to a plain name");
                Node node = Node.At("update", op);
                node.Text = op.Text;
                node.Left = inner;
                node.Flag = true;
                return node;
            }
            if (IsKind("typeof") || IsKind("void") || IsKind("delete") || IsKind("await") || IsKind("yield") || IsKind("new"))
                Fail(Peek(), Shown(Peek()) + " is not in the subset");
            return ParsePostfix();
        }

        Node ParsePostfix()
        {
            Node node = ParsePrimary();
            while (true)
            {
                if (IsOp("("))
                {
                    Tok at = Next();
                    Node call = Node.At("call", at);
                    if (node.Kind == "ident")
                    {
                        call.Text = node.Text;
                        call.Line = node.Line;
                        call.Col = node.Col;
                    }
                    else if (node.Kind == "member") Fail(at, "method calls are not in the subset; call a Vire definition by its name");
                    else Fail(at, "only a plain name can be called");
                    call.Nodes = new List<Node>();
                    if (!IsOp(")"))
                    {
                        while (true)
                        {
                            if (IsOp("...")) Fail(Peek(), "spread arguments are not in the subset");
                            call.Nodes.Add(ParseAssign());
                            if (IsOp(",")) { Next(); if (IsOp(")")) break; continue; }
                            break;
                        }
                    }
                    Expect(")", ")");
                    node = call;
                    continue;
                }
                if (IsOp("["))
                {
                    Tok at = Next();
                    Node index = Node.At("index", at);
                    index.Left = node;
                    index.Right = ParseExpr();
                    Expect("]", "]");
                    node = index;
                    continue;
                }
                if (IsOp("."))
                {
                    Tok at = Next();
                    if (!IsKind("ident")) Fail(Peek(), "expected a property name");
                    Node mem = Node.At("member", at);
                    mem.Left = node;
                    mem.Text = Next().Text;
                    node = mem;
                    continue;
                }
                if (IsOp("++") || IsOp("--"))
                {
                    Tok op = Next();
                    if (node.Kind != "ident") Fail(op, "increment only applies to a plain name");
                    Node upd = Node.At("update", op);
                    upd.Text = op.Text;
                    upd.Left = node;
                    node = upd;
                    continue;
                }
                break;
            }
            return node;
        }

        Node ParsePrimary()
        {
            Tok tok = Peek();
            if (tok.Kind == "number") { Next(); Node n = Node.At("num", tok); n.Text = tok.Text; n.Flag = tok.Whole; return n; }
            if (tok.Kind == "string") { Next(); Node n = Node.At("str", tok); n.Text = tok.Text; return n; }
            if (tok.Kind == "template") { Next(); return Template(tok); }
            if (tok.Kind == "true" || tok.Kind == "false")
            {
                Next();
                Node n = Node.At("bool", tok);
                n.Flag = tok.Kind == "true";
                return n;
            }
            if (tok.Kind == "null") { Next(); return Node.At("none", tok); }
            if (tok.Kind == "ident")
            {
                Next();
                if (tok.Text == "undefined") return Node.At("none", tok);
                if (IsOp("=>"))
                {
                    p--;
                    return ParseArrow(false);
                }
                Node n = Node.At("ident", tok);
                n.Text = tok.Text;
                return n;
            }
            if (IsOp("("))
            {
                if (ArrowAhead()) return ParseArrow(false);
                Next();
                Node inner = ParseExpr();
                Expect(")", ")");
                return inner;
            }
            if (IsOp("[")) return ParseArray(tok);
            if (IsOp("{")) return ParseObject(tok);
            if (IsKind("function"))
            {
                if (!ArrowAhead() && true)
                    return ParseFunction(false, false);
            }
            Fail(tok, "expected a value");
            return null;
        }

        Node Template(Tok tok)
        {
            Node node = Node.At("template", tok);
            node.Nodes = new List<Node>();
            for (int i = 0; i < tok.Parts.Count; i++)
            {
                Piece piece = tok.Parts[i];
                if (!piece.IsExpr)
                {
                    Node str = Node.At("str", tok);
                    str.Text = piece.Text;
                    node.Nodes.Add(str);
                }
                else
                {
                    Compiler sub = new Compiler("", file);
                    sub.tokens = piece.Tokens;
                    sub.p = 0;
                    if (sub.IsKind("eof")) Fail(tok, "template expression is empty");
                    Node expr = sub.ParseExpr();
                    if (!sub.IsKind("eof")) Fail(piece.Tokens[0], "template expression has extra tokens");
                    node.Nodes.Add(expr);
                }
            }
            return node;
        }

        Node ParseArray(Tok start)
        {
            Next();
            Node node = Node.At("array", start);
            node.Nodes = new List<Node>();
            if (!IsOp("]"))
            {
                while (true)
                {
                    if (IsOp(",")) Fail(Peek(), "array holes are not in the subset");
                    if (IsOp("...")) Fail(Peek(), "spread is not in the subset");
                    node.Nodes.Add(ParseAssign());
                    if (IsOp(",")) { Next(); if (IsOp("]")) break; continue; }
                    break;
                }
            }
            Expect("]", "]");
            return node;
        }

        Node ParseObject(Tok start)
        {
            Next();
            Node node = Node.At("object", start);
            node.Nodes = new List<Node>();
            if (!IsOp("}"))
            {
                while (true)
                {
                    if (IsOp("...")) Fail(Peek(), "spread is not in the subset");
                    if (IsOp("[")) Fail(Peek(), "computed property names are not in the subset");
                    Node field = null;
                    if (IsKind("ident") || IsKind("string") || IsKind("number"))
                    {
                        Tok key = Next();
                        field = Node.At("field", key);
                        field.Text = key.Kind == "ident" ? key.Text : key.Text;
                        field.Flag = key.Kind == "number";
                        if (IsOp("(")) Fail(key, "object methods are not in the subset");
                        if (IsOp(":"))
                        {
                            Next();
                            field.Left = ParseAssign();
                        }
                        else if (key.Kind == "ident")
                        {
                            field.Left = Node.At("ident", key);
                            field.Left.Text = key.Text;
                        }
                        else Fail(key, "expected :");
                    }
                    else Fail(Peek(), "expected a property name");
                    node.Nodes.Add(field);
                    if (IsOp(",")) { Next(); if (IsOp("}")) break; continue; }
                    break;
                }
            }
            Expect("}", "}");
            return node;
        }

        Ty ParseType()
        {
            Enter();
            Ty ty = ParseTypeAtom();
            while (IsOp("|"))
            {
                Next();
                if (IsKind("null") || IsIdent("undefined"))
                {
                    Next();
                    ty = ty.Copy();
                    ty.NullOk = true;
                    continue;
                }
                Fail(Peek(), "union types other than null and undefined are not in the subset");
            }
            Leave();
            return ty;
        }

        Ty ParseTypeAtom()
        {
            if (IsOp("("))
            {
                Next();
                Ty inner = ParseType();
                Expect(")", ")");
                return ApplyArrays(inner);
            }
            if (IsOp("{")) return ParseTypeBody();
            if (IsKind("void")) { Next(); return ApplyArrays(Ty.Make("void")); }
            if (!IsKind("ident") && !IsKind("string") && !IsKind("number") && !IsKind("boolean") && !IsKind("any"))
                Fail(Peek(), "expected a type");
            Tok name = Next();
            string word = name.Kind == "ident" ? name.Text : name.Kind;
            if (IsOp("<"))
            {
                Next();
                Ty arg = ParseType();
                Expect(">", ">");
                if (word != "Array") Fail(name, "generic types other than Array are not in the subset");
                Ty list = Ty.Make("list");
                list.Elem = arg;
                return ApplyArrays(list);
            }
            Ty ty = NamedType(word, name);
            return ApplyArrays(ty);
        }

        Ty ApplyArrays(Ty ty)
        {
            while (IsOp("["))
            {
                Next();
                Expect("]", "]");
                Ty list = Ty.Make("list");
                list.Elem = ty;
                ty = list;
            }
            return ty;
        }

        Ty NamedType(string word, Tok at)
        {
            if (word == "number") return Ty.Make("num");
            if (word == "string") return Ty.Make("str");
            if (word == "boolean") return Ty.Make("bool");
            if (word == "any" || word == "unknown") return Ty.Make("any");
            if (word == "null" || word == "undefined") return Ty.Make("none");
            if (word == "object") return Ty.Make("map");
            if (word == "void" || word == "never")
            {
                if (word == "never") Fail(at, "never is not in the subset");
                return Ty.Make("void");
            }
            Ty known;
            if (types.TryGetValue(word, out known)) return known.Copy();
            Fail(at, "unknown type " + word);
            return Ty.Make("any");
        }

        Ty ParseTypeBody()
        {
            Next();
            Ty ty = Ty.Make("map");
            ty.Fields = new Dictionary<string, Ty>();
            if (!IsOp("}"))
            {
                while (true)
                {
                    if (!IsKind("ident") && !IsKind("string")) Fail(Peek(), "expected a field name");
                    Tok name = Next();
                    string field = name.Text;
                    bool optional = false;
                    if (IsOp("?")) { optional = true; Next(); }
                    if (IsOp("(")) Fail(name, "call signatures are not in the subset");
                    Expect(":", ":");
                    Ty fieldTy = ParseType();
                    if (optional)
                    {
                        fieldTy = fieldTy.Copy();
                        fieldTy.NullOk = true;
                    }
                    if (ty.Fields.ContainsKey(field)) Fail(name, field + " is already a field");
                    ty.Fields[field] = fieldTy;
                    if (IsOp(";") || IsOp(",")) { Next(); if (IsOp("}")) break; continue; }
                    break;
                }
            }
            Expect("}", "}");
            return ty;
        }

        void ParseTypeAlias(bool exported)
        {
            if (IsKind("type")) Next();
            else Next();
            if (!IsKind("ident")) Fail(Peek(), "expected a type name");
            Tok name = Next();
            if (IsOp("<")) Fail(name, "generic types are not in the subset");
            Expect("=", "=");
            Ty ty = ParseType();
            if (types.ContainsKey(name.Text)) Fail(name, name.Text + " is already a type");
            types[name.Text] = ty;
            ExpectSemi();
            if (exported) { }
        }

        void ParseInterface(bool exported)
        {
            Tok start = Next();
            if (!IsKind("ident")) Fail(Peek(), "expected an interface name");
            Tok name = Next();
            if (IsOp("<")) Fail(name, "generic interfaces are not in the subset");
            if (IsKind("extends"))
            {
                Next();
                while (true)
                {
                    if (!IsKind("ident")) Fail(Peek(), "expected an interface name");
                    Next();
                    if (IsOp(",")) { Next(); continue; }
                    break;
                }
            }
            Ty ty = ParseTypeBody();
            if (types.ContainsKey(name.Text)) Fail(name, name.Text + " is already a type");
            types[name.Text] = ty;
            if (exported || start == null) { }
        }

        void Check()
        {
            scope = new Scope(null);
            for (int i = 0; i < imports.Count; i++)
            {
                Node imp = imports[i];
                if (imp.Flag) continue;
                if (imp.Nodes == null) continue;
                for (int n = 0; n < imp.Nodes.Count; n++)
                {
                    Node one = imp.Nodes[n];
                    Bind bind = new Bind();
                    bind.Vire = one.Alt;
                    bind.Ty = Ty.Make("any");
                    bind.Fn = true;
                    bind.Arity = -1;
                    bind.Mutable = false;
                    Add(one.Alt, bind, one);
                }
            }
            for (int i = 0; i < top.Count; i++)
            {
                Node item = top[i];
                if (item.Kind == "fn") NoteFunction(item);
                else if (item.Kind == "var")
                {
                    for (int n = 0; n < item.Nodes.Count; n++)
                    {
                        Node decl = item.Nodes[n];
                        if (decl.Left != null && decl.Left.Kind == "fn") NoteFunction(decl.Left);
                    }
                }
            }
            Scope saved = scope;
            for (int i = 0; i < top.Count; i++)
            {
                Node item = top[i];
                if (item.Kind != "var") continue;
                for (int n = 0; n < item.Nodes.Count; n++)
                {
                    Node decl = item.Nodes[n];
                    if (decl.Left != null && decl.Left.Kind == "fn") continue;
                    Ty got = CheckExpr(decl.Left, false);
                    Ty want = decl.Type == null ? got : decl.Type;
                    if (decl.Type != null && !Fits(got, decl.Type))
                        Fail(decl, decl.Text + " is " + ShowTy(got) + " and the annotation wants " + ShowTy(decl.Type));
                    Bind bind = new Bind();
                    bind.Vire = Public(decl.Text, item.Flag, decl);
                    bind.Ty = want ?? Ty.Make("any");
                    bind.Mutable = false;
                    Add(decl.Text, bind, decl);
                    decl.Alt = bind.Vire;
                }
            }
            scope = saved;
            for (int i = 0; i < top.Count; i++)
            {
                Node item = top[i];
                if (item.Kind == "fn") CheckFn(item);
                else if (item.Kind == "var")
                {
                    for (int n = 0; n < item.Nodes.Count; n++)
                    {
                        if (item.Nodes[n].Left != null && item.Nodes[n].Left.Kind == "fn")
                            CheckFn(item.Nodes[n].Left);
                    }
                }
            }
            for (int i = 0; i < exports.Count; i++)
            {
                Node one = exports[i];
                Bind bind = scope.Find(one.Text);
                if (bind == null) Fail(one, one.Text + " is not defined in this file");
                Reserve(one.Alt, one);
                one.Flag2 = bind.Fn && bind.Arity >= 0;
                one.Arity = bind.Arity;
            }
        }

        void NoteFunction(Node fn)
        {
            if (string.IsNullOrEmpty(fn.Text)) Fail(fn, "a function needs a name");
            Reserve(Public(fn.Text, fn.Flag, fn), fn);
            Bind bind = new Bind();
            bind.Vire = Public(fn.Text, fn.Flag, fn);
            bind.Fn = true;
            bind.Arity = fn.Nodes.Count;
            bind.Ty = fn.Type ?? Ty.Make("any");
            bind.Mutable = false;
            fn.Alt = bind.Vire;
            Add(fn.Text, bind, fn);
        }

        string Public(string name, bool exported, Node at)
        {
            bool listed = false;
            for (int i = 0; i < exports.Count; i++)
            {
                if (exports[i].Text == name && exports[i].Alt == name) listed = true;
            }
            if (exported || listed)
            {
                Reserve(name, at);
                return name;
            }
            return prefix + name;
        }

        void Reserve(string name, Node at)
        {
            if (VireWords.Contains(name)) Fail(at, name + " is reserved by Vire");
            if (BuiltinArity.ContainsKey(name)) Fail(at, name + " is a Vire builtin and cannot be defined");
        }

        void Add(string name, Bind bind, Node at)
        {
                if (VireWords.Contains(name) && bind.Vire == name)
                    Fail(at, name + " is reserved by Vire");
                if (scope.Here(name)) Fail(at, name + " is already defined");
                scope.Put(name, bind);
        }

        void CheckFn(Node fn)
        {
            Scope outer = scope;
            scope = new Scope(outer);
            HashSet<string> used = new HashSet<string>();
            used.Add(fn.Alt);
            for (int i = 0; i < fn.Nodes.Count; i++)
            {
                Node param = fn.Nodes[i];
                string vire = LocalName(param.Text, used, param);
                param.Alt = vire;
                Bind bind = new Bind();
                bind.Vire = vire;
                bind.Ty = param.Type ?? Ty.Make("any");
                bind.Mutable = true;
                Add(param.Text, bind, param);
            }
            bool saw = CheckBody(fn.Body, fn.Type, used);
            if (fn.Type != null && fn.Type.K != "void" && fn.Type.K != "any" && !saw)
                Fail(fn, fn.Text + " is missing a return value");
            scope = outer;
        }

        bool CheckBody(List<Node> body, Ty ret, HashSet<string> used)
        {
            bool saw = false;
            if (body == null) return false;
            for (int i = 0; i < body.Count; i++)
                if (CheckStmt(body[i], ret, used)) saw = true;
            return saw;
        }

        bool CheckStmt(Node stmt, Ty ret, HashSet<string> used)
        {
            if (stmt.Kind == "block")
            {
                Scope outer = scope;
                scope = new Scope(outer);
                bool saw = CheckBody(stmt.Body, ret, used);
                scope = outer;
                return saw;
            }
            if (stmt.Kind == "var")
            {
                for (int i = 0; i < stmt.Nodes.Count; i++)
                {
                    Node decl = stmt.Nodes[i];
                    Ty got = CheckExpr(decl.Left, false);
                    if (decl.Type != null && !Fits(got, decl.Type))
                        Fail(decl, decl.Text + " is " + ShowTy(got) + " and the annotation wants " + ShowTy(decl.Type));
                    string vire = LocalName(decl.Text, used, decl);
                    decl.Alt = vire;
                    Bind bind = new Bind();
                    bind.Vire = vire;
                    bind.Ty = decl.Type ?? got ?? Ty.Make("any");
                    bind.Mutable = decl.Flag2;
                    Add(decl.Text, bind, decl);
                }
                return false;
            }
            if (stmt.Kind == "if")
            {
                CheckCond(stmt.Left);
                bool a = CheckBody(stmt.Body, ret, used);
                bool b = false;
                if (stmt.Right != null) b = CheckStmt(stmt.Right, ret, used);
                if (stmt.Other != null) b = CheckBody(stmt.Other, ret, used);
                return a && (stmt.Right != null || stmt.Other != null) && b;
            }
            if (stmt.Kind == "while")
            {
                CheckCond(stmt.Left);
                loopDepth++;
                CheckBody(stmt.Body, ret, used);
                loopDepth--;
                return false;
            }
            if (stmt.Kind == "forof")
            {
                Ty seq = CheckExpr(stmt.Left, false);
                if (seq.K != "any" && seq.K != "list" && seq.K != "str" && seq.K != "map")
                    Fail(stmt, "for...of needs a list, text, or map");
                Scope outer = scope;
                scope = new Scope(outer);
                string vire = LocalName(stmt.Text, used, stmt);
                stmt.Alt = vire;
                Bind bind = new Bind();
                bind.Vire = vire;
                bind.Mutable = stmt.Flag;
                bind.Ty = stmt.Type ?? (seq.K == "list" ? (seq.Elem ?? Ty.Make("any")) : seq.K == "str" ? Ty.Make("str") : Ty.Make("any"));
                if (stmt.Type != null && !Fits(bind.Ty, stmt.Type) && seq.K != "any")
                    Fail(stmt, "loop name does not match the list");
                Add(stmt.Text, bind, stmt);
                loopDepth++;
                CheckBody(stmt.Body, ret, used);
                loopDepth--;
                scope = outer;
                return false;
            }
            if (stmt.Kind == "for")
            {
                Scope outer = scope;
                scope = new Scope(outer);
                if (stmt.Init != null) CheckStmt(stmt.Init, ret, used);
                if (stmt.Left != null) CheckCond(stmt.Left);
                if (stmt.Right != null)
                {
                    if (stmt.Right.Kind != "assign" && stmt.Right.Kind != "update" && stmt.Right.Kind != "call")
                        Fail(stmt.Right, "for update must assign, increment, or call");
                    CheckExpr(stmt.Right, false);
                }
                if (stmt.Right != null && ContinueTargets(stmt.Body))
                    Fail(stmt, "continue in a for loop that has an update is not in the subset; use while");
                loopDepth++;
                CheckBody(stmt.Body, ret, used);
                loopDepth--;
                scope = outer;
                return false;
            }
            if (stmt.Kind == "return")
            {
                Ty got = stmt.Left == null ? Ty.Make("none") : CheckExpr(stmt.Left, false);
                if (ret != null && ret.K == "void" && stmt.Left != null)
                    Fail(stmt, "a void function cannot return a value");
                if (ret != null && ret.K != "void" && ret.K != "any" && !Fits(got, ret))
                    Fail(stmt, "return is " + ShowTy(got) + " and the function wants " + ShowTy(ret));
                return true;
            }
            if (stmt.Kind == "break" || stmt.Kind == "continue")
            {
                if (loopDepth == 0) Fail(stmt, stmt.Kind + " is outside a loop");
                return false;
            }
            if (stmt.Kind == "try")
            {
                bool a = CheckBody(stmt.Body, ret, used);
                Scope outer = scope;
                scope = new Scope(outer);
                if (!string.IsNullOrEmpty(stmt.Text))
                {
                    string vire = LocalName(stmt.Text, used, stmt);
                    stmt.Alt = vire;
                    Bind bind = new Bind();
                    bind.Vire = vire;
                    bind.Ty = stmt.Type ?? Ty.Make("str");
                    bind.Mutable = false;
                    Add(stmt.Text, bind, stmt);
                }
                bool b = CheckBody(stmt.Other, ret, used);
                scope = outer;
                return a && b;
            }
            if (stmt.Kind == "say")
            {
                CheckExpr(stmt.Left, false);
                return false;
            }
            if (stmt.Kind == "expr")
            {
                CheckExpr(stmt.Left, false);
                return false;
            }
            Fail(stmt, "that statement is not supported");
            return false;
        }

        static bool ContinueTargets(List<Node> body)
        {
            if (body == null) return false;
            for (int i = 0; i < body.Count; i++)
                if (ContinueNode(body[i])) return true;
            return false;
        }

        static bool ContinueNode(Node node)
        {
            if (node == null) return false;
            if (node.Kind == "continue") return true;
            if (node.Kind == "while" || node.Kind == "for" || node.Kind == "forof") return false;
            if (node.Body != null && ContinueTargets(node.Body)) return true;
            if (node.Other != null && ContinueTargets(node.Other)) return true;
            if (node.Kind == "if" && node.Right != null && ContinueNode(node.Right)) return true;
            return false;
        }

        void CheckCond(Node expr)
        {
            Ty ty = CheckExpr(expr, true);
            if (ty.K == "list" || ty.K == "map")
                Fail(expr, "conditions cannot be lists or maps; compare a length or a field");
        }

        Ty CheckExpr(Node expr, bool cond)
        {
            if (expr == null) return Ty.Make("none");
            if (expr.Kind == "num") return Ty.Make("num");
            if (expr.Kind == "str") return Ty.Make("str");
            if (expr.Kind == "bool") return Ty.Make("bool");
            if (expr.Kind == "none") return Ty.Make("none");
            if (expr.Kind == "ident")
            {
                Bind bind = scope.Find(expr.Text);
                if (bind == null)
                {
                    int known;
                    if (BuiltinArity.TryGetValue(expr.Text, out known))
                    {
                        if (known != 0) Fail(expr, expr.Text + " is a function; call it");
                        return BuiltinTy(expr.Text);
                    }
                    if (VireWords.Contains(expr.Text)) Fail(expr, expr.Text + " is reserved by Vire");
                    return Ty.Make("any");
                }
                expr.Alt = bind.Vire;
                return bind.Ty ?? Ty.Make("any");
            }
            if (expr.Kind == "unary")
            {
                Ty inner = CheckExpr(expr.Left, expr.Text == "!");
                if (expr.Text == "!")
                {
                    if (inner.K == "list" || inner.K == "map")
                        Fail(expr, "not on a list or map does not match JavaScript; compare length");
                    return Ty.Make("bool");
                }
                if (expr.Text == "+") return Ty.Make("num");
                if (inner.K != "any" && inner.K != "num") Fail(expr, "minus applies to numbers");
                return Ty.Make("num");
            }
            if (expr.Kind == "update")
            {
                CheckExpr(expr.Left, false);
                Bind bind = scope.Find(expr.Left.Text);
                if (bind == null) Fail(expr, expr.Left.Text + " has no value");
                if (!bind.Mutable) Fail(expr, expr.Left.Text + " cannot be changed");
                if (bind.Ty.K != "any" && bind.Ty.K != "num") Fail(expr, "increment applies to numbers");
                expr.Left.Alt = bind.Vire;
                return Ty.Make("num");
            }
            if (expr.Kind == "bin")
            {
                if (expr.Text == "&&" || expr.Text == "||")
                {
                    if (!cond) Fail(expr, "&& and || yield booleans; use if / else when you need a value");
                    CheckCond(expr.Left);
                    CheckCond(expr.Right);
                    return Ty.Make("bool");
                }
                Ty left = CheckExpr(expr.Left, false);
                Ty right = CheckExpr(expr.Right, false);
                if (expr.Text == "+")
                {
                    if (left.K == "str" || right.K == "str") return Ty.Make("str");
                    if (left.K == "list" && right.K == "list") return Ty.Make("list");
                    if (left.K == "any" || right.K == "any") return Ty.Make("any");
                    if (left.K == "num" && right.K == "num") return Ty.Make("num");
                    Fail(expr, "plus needs numbers, text, or lists");
                }
                if (expr.Text == "==" || expr.Text == "!=" || expr.Text == "===" || expr.Text == "!==")
                    return Ty.Make("bool");
                if (left.K != "any" && left.K != "num" || right.K != "any" && right.K != "num")
                    Fail(expr, expr.Text + " needs two numbers");
                if (expr.Text == "<" || expr.Text == ">" || expr.Text == "<=" || expr.Text == ">=")
                    return Ty.Make("bool");
                return Ty.Make("num");
            }
            if (expr.Kind == "call")
            {
                if (expr.Text == "eval" || expr.Text == "Function" || expr.Text == "require")
                    Fail(expr, "eval, Function, and require are not in the subset");
                if (expr.Text == "say") Fail(expr, "say is a statement, not a value");
                for (int i = 0; i < expr.Nodes.Count; i++) CheckExpr(expr.Nodes[i], false);
                Bind bind = scope.Find(expr.Text);
                if (bind != null && !bind.Fn && bind.Arity == 0 && !BuiltinArity.ContainsKey(expr.Text))
                    Fail(expr, expr.Text + " is a value, not a function");
                if (bind != null && bind.Fn && bind.Arity >= 0 && expr.Nodes.Count != bind.Arity)
                    Fail(expr, expr.Text + " takes " + bind.Arity + " values, got " + expr.Nodes.Count);
                int arity;
                if (BuiltinArity.TryGetValue(expr.Text, out arity))
                {
                    if (expr.Nodes.Count != arity)
                        Fail(expr, expr.Text + " takes " + arity + " values, got " + expr.Nodes.Count);
                    if (bind != null) expr.Alt = expr.Text;
                    return BuiltinTy(expr.Text);
                }
                if (bind == null && VireWords.Contains(expr.Text))
                    Fail(expr, expr.Text + " is reserved by Vire");
                if (bind != null) expr.Alt = bind.Vire;
                if (bind != null && bind.Fn) return bind.Ty ?? Ty.Make("any");
                if (bind != null) Fail(expr, expr.Text + " is a value, not a function");
                return Ty.Make("any");
            }
            if (expr.Kind == "index")
            {
                Ty left = CheckExpr(expr.Left, false);
                Ty key = CheckExpr(expr.Right, false);
                if (left.K == "list" || left.K == "str")
                {
                    if (key.K != "any" && key.K != "num") Fail(expr, "an index must be a number");
                    return left.K == "str" ? Ty.Make("str") : (left.Elem ?? Ty.Make("any"));
                }
                if (left.K == "map")
                {
                    if (key.K != "any" && key.K != "str" && key.K != "num") Fail(expr, "map keys must be text or numbers");
                    return Ty.Make("any");
                }
                if (left.K != "any") Fail(expr, "index needs a list, text, or map");
                return Ty.Make("any");
            }
            if (expr.Kind == "member")
            {
                Ty left = CheckExpr(expr.Left, false);
                if (left.K == "map" && left.Fields != null)
                {
                    Ty field;
                    if (!left.Fields.TryGetValue(expr.Text, out field))
                        Fail(expr, "map has no field " + expr.Text);
                    return field;
                }
                if (left.K != "any" && left.K != "map")
                    Fail(expr, "property access needs a map");
                return Ty.Make("any");
            }
            if (expr.Kind == "array")
            {
                Ty elem = null;
                for (int i = 0; i < expr.Nodes.Count; i++)
                {
                    Ty one = CheckExpr(expr.Nodes[i], false);
                    if (elem == null) elem = one;
                    else if (elem.K != one.K) elem = Ty.Make("any");
                }
                Ty list = Ty.Make("list");
                list.Elem = elem ?? Ty.Make("any");
                return list;
            }
            if (expr.Kind == "object")
            {
                Ty map = Ty.Make("map");
                map.Fields = new Dictionary<string, Ty>();
                for (int i = 0; i < expr.Nodes.Count; i++)
                {
                    Node field = expr.Nodes[i];
                    Ty one = CheckExpr(field.Left, false);
                    if (map.Fields.ContainsKey(field.Text)) Fail(field, field.Text + " is already a field");
                    map.Fields[field.Text] = one;
                }
                return map;
            }
            if (expr.Kind == "template")
            {
                for (int i = 0; i < expr.Nodes.Count; i++) CheckExpr(expr.Nodes[i], false);
                return Ty.Make("str");
            }
            if (expr.Kind == "assign")
            {
                CheckAssign(expr);
                return CheckExpr(expr.Right, false);
            }
            if (expr.Kind == "fn") Fail(expr, "nested functions are not in the subset");
            Fail(expr, "that expression is not supported");
            return Ty.Make("any");
        }

        void CheckAssign(Node expr)
        {
            Node left = expr.Left;
            Ty right = CheckExpr(expr.Right, false);
            if (left.Kind == "ident")
            {
                Bind bind = scope.Find(left.Text);
                if (bind == null) Fail(left, left.Text + " has no value");
                if (!bind.Mutable) Fail(left, left.Text + " cannot be changed");
                if (expr.Text != "=")
                {
                    if (expr.Text == "+=" && (bind.Ty.K == "str" || right.K == "str")) { }
                    else if (bind.Ty.K != "any" && bind.Ty.K != "num") Fail(expr, "that assignment needs a number");
                }
                else if (!Fits(right, bind.Ty)) Fail(expr, left.Text + " cannot take " + ShowTy(right));
                left.Alt = bind.Vire;
                return;
            }
            Ty target = CheckExpr(left.Left, false);
            CheckExpr(left.Right == null ? null : left.Kind == "member" ? null : left.Right, false);
            if (left.Kind == "member")
            {
                if (target.K != "any" && target.K != "map") Fail(left, "property assignment needs a map");
            }
            else if (target.K != "any" && target.K != "list" && target.K != "map")
                Fail(left, "index assignment needs a list or a map");
            if (expr.Text != "=") CheckExpr(expr.Right, false);
        }

        static bool Fits(Ty got, Ty want)
        {
            if (got == null || want == null) return true;
            if (want.K == "any" || got.K == "any") return true;
            if (got.K == "none") return want.NullOk || want.K == "none" || want.K == "void";
            if (want.K == "void") return got.K == "none";
            if (got.K != want.K) return false;
            if (want.K == "list" && want.Elem != null && got.Elem != null && want.Elem.K != "any" && got.Elem.K != "any" && got.Elem.K != want.Elem.K)
                return false;
            if (want.K == "map" && want.Fields != null && got.Fields != null)
            {
                foreach (KeyValuePair<string, Ty> pair in want.Fields)
                {
                    Ty field;
                    if (!got.Fields.TryGetValue(pair.Key, out field)) return false;
                    if (!Fits(field, pair.Value)) return false;
                }
            }
            return true;
        }

        static string ShowTy(Ty ty)
        {
            if (ty == null) return "any";
            if (ty.K == "num") return "number";
            if (ty.K == "str") return "string";
            if (ty.K == "bool") return "boolean";
            if (ty.K == "none") return "null";
            if (ty.K == "list") return "array";
            if (ty.K == "map") return "object";
            if (ty.K == "void") return "void";
            return "any";
        }

        static Ty BuiltinTy(string name)
        {
            if (name == "length" || name == "abs" || name == "min" || name == "max" || name == "round" || name == "pick" || name == "number" || name == "find" || name == "clock_unix" || name == "ticks" || name == "shl8" || name == "idiv")
                return Ty.Make("num");
            if (name == "text" || name == "lower" || name == "upper" || name == "read" || name == "json" || name == "escape" || name == "join" || name == "replace" || name == "getenv" || name == "fetch" || name == "chr" || name == "now" || name == "kind")
                return Ty.Make("str");
            if (name == "has" || name == "begins" || name == "ends" || name == "exists" || name == "linux")
                return Ty.Make("bool");
            if (name == "keys" || name == "split" || name == "files" || name == "folders" || name == "span" || name == "sort" || name == "hex" || name == "hash" || name == "digest" || name == "hmac" || name == "os_random")
                return Ty.Make("list");
            return Ty.Make("any");
        }

        string LocalName(string name, HashSet<string> used, Node at)
        {
            if (VireWords.Contains(name))
            {
                string alt = name + "_v";
                int n = 2;
                while (used.Contains(alt) || VireWords.Contains(alt) || BuiltinArity.ContainsKey(alt))
                {
                    alt = name + "_v" + n.ToString(CultureInfo.InvariantCulture);
                    n++;
                }
                used.Add(alt);
                return alt;
            }
            if (used.Contains(name))
            {
                temps++;
                string alt = name + "_" + temps.ToString(CultureInfo.InvariantCulture);
                while (used.Contains(alt))
                {
                    temps++;
                    alt = name + "_" + temps.ToString(CultureInfo.InvariantCulture);
                }
                used.Add(alt);
                return alt;
            }
            used.Add(name);
            if (at == null) return name;
            return name;
        }

        string Emit()
        {
            StringBuilder buf = new StringBuilder();
            HashSet<string> seenUse = new HashSet<string>();
            for (int i = 0; i < imports.Count; i++)
            {
                if (imports[i].Flag) continue;
                string spec = CleanSpec(imports[i].Text);
                if (seenUse.Contains(spec)) continue;
                seenUse.Add(spec);
                buf.Append("use ");
                buf.Append(Quote(spec));
                buf.Append('\n');
            }
            for (int i = 0; i < top.Count; i++) EmitTop(buf, top[i]);
            for (int i = 0; i < exports.Count; i++)
            {
                Node one = exports[i];
                if (one.Text == one.Alt) continue;
                Bind bind = scope.Find(one.Text);
                buf.Append("define ");
                buf.Append(one.Alt);
                if (bind != null && bind.Fn && bind.Arity > 0)
                {
                    buf.Append(" with ");
                    for (int a = 0; a < bind.Arity; a++)
                    {
                        if (a > 0) buf.Append(", ");
                        buf.Append("a");
                        buf.Append(a.ToString(CultureInfo.InvariantCulture));
                    }
                    buf.Append('\n');
                    buf.Append("  return ");
                    buf.Append(bind.Vire);
                    buf.Append(" with ");
                    for (int a = 0; a < bind.Arity; a++)
                    {
                        if (a > 0) buf.Append(", ");
                        buf.Append("a");
                        buf.Append(a.ToString(CultureInfo.InvariantCulture));
                    }
                    buf.Append('\n');
                }
                else
                {
                    buf.Append('\n');
                    buf.Append("  return ");
                    buf.Append(bind == null ? one.Text : bind.Vire);
                    buf.Append('\n');
                }
                buf.Append("end\n");
            }
            return buf.ToString();
        }

        void EmitTop(StringBuilder buf, Node item)
        {
            if (item.Kind == "fn") EmitFn(buf, item);
            else if (item.Kind == "var")
            {
                for (int i = 0; i < item.Nodes.Count; i++)
                {
                    Node decl = item.Nodes[i];
                    if (decl.Left != null && decl.Left.Kind == "fn") EmitFn(buf, decl.Left);
                    else
                    {
                        buf.Append("define ");
                        buf.Append(decl.Alt);
                        buf.Append('\n');
                        buf.Append("  return ");
                        EmitExpr(buf, decl.Left);
                        buf.Append('\n');
                        buf.Append("end\n");
                    }
                }
            }
        }

        void EmitFn(StringBuilder buf, Node fn)
        {
            buf.Append("define ");
            buf.Append(fn.Alt);
            if (fn.Nodes.Count > 0)
            {
                buf.Append(" with ");
                for (int i = 0; i < fn.Nodes.Count; i++)
                {
                    if (i > 0) buf.Append(", ");
                    buf.Append(fn.Nodes[i].Alt);
                }
            }
            buf.Append('\n');
            EmitBody(buf, fn.Body, "  ");
            buf.Append("end\n");
        }

        void EmitBody(StringBuilder buf, List<Node> body, string indent)
        {
            if (body == null) return;
            for (int i = 0; i < body.Count; i++) EmitStmt(buf, body[i], indent);
        }

        void EmitStmt(StringBuilder buf, Node stmt, string indent)
        {
            if (stmt.Kind == "block") { EmitBody(buf, stmt.Body, indent); return; }
            if (stmt.Kind == "var")
            {
                for (int i = 0; i < stmt.Nodes.Count; i++)
                {
                    buf.Append(indent);
                    buf.Append("let ");
                    buf.Append(stmt.Nodes[i].Alt);
                    buf.Append(" be ");
                    EmitExpr(buf, stmt.Nodes[i].Left);
                    buf.Append('\n');
                }
                return;
            }
            if (stmt.Kind == "if") { EmitIf(buf, stmt, indent); return; }
            if (stmt.Kind == "while")
            {
                buf.Append(indent);
                buf.Append("while ");
                EmitExpr(buf, stmt.Left);
                buf.Append('\n');
                EmitBody(buf, stmt.Body, indent + "  ");
                buf.Append(indent);
                buf.Append("end\n");
                return;
            }
            if (stmt.Kind == "forof")
            {
                buf.Append(indent);
                buf.Append("for ");
                buf.Append(stmt.Alt);
                buf.Append(" in ");
                EmitExpr(buf, stmt.Left);
                buf.Append('\n');
                EmitBody(buf, stmt.Body, indent + "  ");
                buf.Append(indent);
                buf.Append("end\n");
                return;
            }
            if (stmt.Kind == "for")
            {
                if (stmt.Init != null) EmitStmt(buf, stmt.Init, indent);
                buf.Append(indent);
                buf.Append("while ");
                if (stmt.Left == null) buf.Append("true");
                else EmitExpr(buf, stmt.Left);
                buf.Append('\n');
                EmitBody(buf, stmt.Body, indent + "  ");
                if (stmt.Right != null) EmitUpdate(buf, stmt.Right, indent + "  ");
                buf.Append(indent);
                buf.Append("end\n");
                return;
            }
            if (stmt.Kind == "return")
            {
                buf.Append(indent);
                buf.Append("return ");
                if (stmt.Left == null) buf.Append("none");
                else EmitExpr(buf, stmt.Left);
                buf.Append('\n');
                return;
            }
            if (stmt.Kind == "break") { buf.Append(indent); buf.Append("stop\n"); return; }
            if (stmt.Kind == "continue") { buf.Append(indent); buf.Append("skip\n"); return; }
            if (stmt.Kind == "try")
            {
                buf.Append(indent);
                buf.Append("try\n");
                EmitBody(buf, stmt.Body, indent + "  ");
                buf.Append(indent);
                buf.Append("miss");
                if (!string.IsNullOrEmpty(stmt.Alt))
                {
                    buf.Append(' ');
                    buf.Append(stmt.Alt);
                }
                buf.Append('\n');
                EmitBody(buf, stmt.Other, indent + "  ");
                buf.Append(indent);
                buf.Append("end\n");
                return;
            }
            if (stmt.Kind == "say")
            {
                buf.Append(indent);
                buf.Append("say ");
                EmitExpr(buf, stmt.Left);
                buf.Append('\n');
                return;
            }
            if (stmt.Kind == "expr")
            {
                EmitUpdate(buf, stmt.Left, indent);
                return;
            }
            Fail(stmt, "that statement is not supported");
        }

        void EmitIf(StringBuilder buf, Node stmt, string indent)
        {
            buf.Append(indent);
            buf.Append("if ");
            EmitExpr(buf, stmt.Left);
            buf.Append('\n');
            EmitBody(buf, stmt.Body, indent + "  ");
            if (stmt.Right != null)
            {
                buf.Append(indent);
                buf.Append("else ");
                EmitIf(buf, stmt.Right, indent);
                return;
            }
            if (stmt.Other != null)
            {
                buf.Append(indent);
                buf.Append("else\n");
                EmitBody(buf, stmt.Other, indent + "  ");
            }
            buf.Append(indent);
            buf.Append("end\n");
        }

        void EmitUpdate(StringBuilder buf, Node expr, string indent)
        {
            if (expr.Kind == "assign")
            {
                EmitAssign(buf, expr, indent);
                return;
            }
            if (expr.Kind == "update")
            {
                buf.Append(indent);
                buf.Append("let ");
                buf.Append(expr.Left.Alt ?? expr.Left.Text);
                buf.Append(" be ");
                buf.Append(expr.Left.Alt ?? expr.Left.Text);
                buf.Append(expr.Text == "++" ? " + 1\n" : " - 1\n");
                return;
            }
            if (expr.Kind == "call")
            {
                buf.Append(indent);
                EmitCall(buf, expr);
                buf.Append('\n');
                return;
            }
            Fail(expr, "that expression is not a statement");
        }

        void EmitAssign(StringBuilder buf, Node expr, string indent)
        {
            Node left = expr.Left;
            if (left.Kind == "ident" && expr.Text == "=")
            {
                buf.Append(indent);
                buf.Append("let ");
                buf.Append(left.Alt ?? left.Text);
                buf.Append(" be ");
                EmitExpr(buf, expr.Right);
                buf.Append('\n');
                return;
            }
            if (left.Kind == "ident")
            {
                buf.Append(indent);
                buf.Append("let ");
                buf.Append(left.Alt ?? left.Text);
                buf.Append(" be ");
                buf.Append(left.Alt ?? left.Text);
                buf.Append(' ');
                buf.Append(expr.Text.Substring(0, 1));
                buf.Append(' ');
                EmitExpr(buf, expr.Right);
                buf.Append('\n');
                return;
            }
            if (expr.Text != "=") Fail(expr, "that assignment is not supported");
            buf.Append(indent);
            buf.Append("put ");
            EmitExpr(buf, expr.Right);
            buf.Append(" into ");
            buf.Append(left.Left.Alt ?? left.Left.Text);
            buf.Append(" at ");
            if (left.Kind == "member") buf.Append(Quote(left.Text));
            else EmitExpr(buf, left.Right);
            buf.Append('\n');
        }

        void EmitExpr(StringBuilder buf, Node expr)
        {
            if (expr.Kind == "bin" || expr.Kind == "unary" || expr.Kind == "call" || expr.Kind == "index" || expr.Kind == "member" || expr.Kind == "template")
            {
                buf.Append('(');
                EmitAtom(buf, expr);
                buf.Append(')');
                return;
            }
            EmitAtom(buf, expr);
        }

        void EmitAtom(StringBuilder buf, Node expr)
        {
            if (expr.Kind == "num") { buf.Append(expr.Text); return; }
            if (expr.Kind == "str") { buf.Append(Quote(expr.Text)); return; }
            if (expr.Kind == "bool") { buf.Append(expr.Flag ? "true" : "false"); return; }
            if (expr.Kind == "none") { buf.Append("none"); return; }
            if (expr.Kind == "ident")
            {
                string name = expr.Alt ?? expr.Text;
                if (name == "now") buf.Append("now");
                else buf.Append(name);
                return;
            }
            if (expr.Kind == "unary")
            {
                if (expr.Text == "!")
                {
                    buf.Append("not ");
                    EmitExpr(buf, expr.Left);
                    return;
                }
                if (expr.Text == "+")
                {
                    buf.Append("number with ");
                    EmitExpr(buf, expr.Left);
                    return;
                }
                buf.Append('-');
                EmitExpr(buf, expr.Left);
                return;
            }
            if (expr.Kind == "bin")
            {
                string op = expr.Text;
                if (op == "&&") op = "and";
                else if (op == "||") op = "or";
                else if (op == "===" || op == "==") op = "==";
                else if (op == "!==" || op == "!=") op = "!=";
                EmitExpr(buf, expr.Left);
                buf.Append(' ');
                buf.Append(op);
                buf.Append(' ');
                EmitExpr(buf, expr.Right);
                return;
            }
            if (expr.Kind == "call") { EmitCall(buf, expr); return; }
            if (expr.Kind == "index" || expr.Kind == "member")
            {
                EmitExpr(buf, expr.Left);
                buf.Append(" at ");
                if (expr.Kind == "member") buf.Append(Quote(expr.Text));
                else EmitExpr(buf, expr.Right);
                return;
            }
            if (expr.Kind == "array")
            {
                buf.Append('[');
                for (int i = 0; i < expr.Nodes.Count; i++)
                {
                    if (i > 0) buf.Append(", ");
                    EmitExpr(buf, expr.Nodes[i]);
                }
                buf.Append(']');
                return;
            }
            if (expr.Kind == "object")
            {
                buf.Append('{');
                for (int i = 0; i < expr.Nodes.Count; i++)
                {
                    if (i > 0) buf.Append(", ");
                    Node field = expr.Nodes[i];
                    if (field.Flag && IsPlainNumber(field.Text)) buf.Append(field.Text);
                    else buf.Append(Quote(field.Text));
                    buf.Append(": ");
                    EmitExpr(buf, field.Left);
                }
                buf.Append('}');
                return;
            }
            if (expr.Kind == "template")
            {
                if (expr.Nodes.Count == 0) { buf.Append("\"\""); return; }
                for (int i = 0; i < expr.Nodes.Count; i++)
                {
                    if (i > 0) buf.Append(" + ");
                    if (expr.Nodes[i].Kind == "str") buf.Append(Quote(expr.Nodes[i].Text));
                    else
                    {
                        buf.Append("text with ");
                        EmitExpr(buf, expr.Nodes[i]);
                    }
                }
                return;
            }
            Fail(expr, "that expression is not supported");
        }

        void EmitCall(StringBuilder buf, Node expr)
        {
            string name = expr.Alt ?? expr.Text;
            if (expr.Nodes.Count == 0)
            {
                if (name == "now") buf.Append("now");
                else buf.Append(name);
                return;
            }
            buf.Append(name);
            buf.Append(" with ");
            for (int i = 0; i < expr.Nodes.Count; i++)
            {
                if (i > 0) buf.Append(", ");
                EmitExpr(buf, expr.Nodes[i]);
            }
        }

        static bool IsPlainNumber(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            int i = 0;
            if (text[0] == '-') return false;
            for (; i < text.Length; i++)
            {
                if (text[i] < '0' || text[i] > '9') return false;
            }
            return true;
        }

        static string Quote(string text)
        {
            StringBuilder buf = new StringBuilder();
            buf.Append('"');
            if (text != null)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    char ch = text[i];
                    if (ch == '\\' || ch == '"') { buf.Append('\\'); buf.Append(ch); }
                    else if (ch == '\n') buf.Append("\\n");
                    else if (ch == '\r') buf.Append("\\r");
                    else if (ch == '\t') buf.Append("\\t");
                    else buf.Append(ch);
                }
            }
            buf.Append('"');
            return buf.ToString();
        }
    }

    sealed class Scope
    {
        readonly Scope parent;
        readonly Dictionary<string, Bind> names = new Dictionary<string, Bind>();
        public Scope(Scope parent) { this.parent = parent; }
        public bool Here(string name) { return names.ContainsKey(name); }
        public void Put(string name, Bind bind) { names[name] = bind; }
        public Bind Find(string name)
        {
            Bind bind;
            if (names.TryGetValue(name, out bind)) return bind;
            if (parent != null) return parent.Find(name);
            return null;
        }
    }

    sealed class Bind
    {
        public string Vire;
        public Ty Ty;
        public bool Mutable;
        public bool Fn;
        public int Arity;
    }

    sealed class Ty
    {
        public string K;
        public Ty Elem;
        public Dictionary<string, Ty> Fields;
        public bool NullOk;
        public static Ty Make(string kind)
        {
            Ty ty = new Ty();
            ty.K = kind;
            return ty;
        }
        public Ty Copy()
        {
            Ty ty = new Ty();
            ty.K = K;
            ty.Elem = Elem;
            ty.Fields = Fields;
            ty.NullOk = NullOk;
            return ty;
        }
    }

    sealed class Node
    {
        public string Kind;
        public string Text;
        public string Alt;
        public int Line;
        public int Col;
        public bool Flag;
        public bool Flag2;
        public bool Top;
        public int Arity;
        public Ty Type;
        public Node Left;
        public Node Right;
        public Node Init;
        public List<Node> Nodes;
        public List<Node> Body;
        public List<Node> Other;
        public static Node At(string kind, Tok tok)
        {
            Node node = new Node();
            node.Kind = kind;
            if (tok != null) { node.Line = tok.Line; node.Col = tok.Col; }
            return node;
        }
    }

    sealed class Tok
    {
        public string Kind;
        public string Text;
        public int Line;
        public int Col;
        public bool Whole;
        public List<Piece> Parts;
        public Tok(string kind, int line, int col)
        {
            Kind = kind;
            Line = line;
            Col = col;
        }
    }

    sealed class Piece
    {
        public bool IsExpr;
        public string Text;
        public List<Tok> Tokens;
    }

    sealed class Scanner
    {
        readonly string source;
        readonly string file;
        int i;
        int line = 1;
        int col = 1;

        public Scanner(string source, string file)
        {
            this.source = source ?? "";
            this.file = file ?? "module";
        }

        public List<Tok> Scan()
        {
            List<Tok> tokens = new List<Tok>();
            if (source.Length > 0 && source[0] == '\uFEFF') i = 1;
            if (source.StartsWith("#!", StringComparison.Ordinal))
            {
                while (i < source.Length && source[i] != '\n') i++;
            }
            while (i < source.Length)
            {
                Skip();
                if (i >= source.Length) break;
                tokens.Add(One());
                if (tokens.Count > 100000) Bad(line, col, "too many tokens");
            }
            tokens.Add(new Tok("eof", line, col));
            return tokens;
        }

        void Bad(int atLine, int atCol, string message)
        {
            throw new VireError(file.Replace('\\', '/') + ":" + atLine + ":" + atCol + ": " + message, atLine, atCol);
        }

        void Skip()
        {
            while (i < source.Length)
            {
                char ch = source[i];
                if (ch == ' ' || ch == '\t') { i++; col++; continue; }
                if (ch == '\r') { i++; col++; continue; }
                if (ch == '\n') { i++; line++; col = 1; continue; }
                if (ch == '/' && i + 1 < source.Length && source[i + 1] == '/')
                {
                    i += 2;
                    col += 2;
                    while (i < source.Length && source[i] != '\n') { i++; col++; }
                    continue;
                }
                if (ch == '/' && i + 1 < source.Length && source[i + 1] == '*')
                {
                    int sl = line;
                    int sc = col;
                    i += 2;
                    col += 2;
                    bool closed = false;
                    while (i < source.Length)
                    {
                        if (source[i] == '\n') { i++; line++; col = 1; continue; }
                        if (source[i] == '*' && i + 1 < source.Length && source[i + 1] == '/')
                        {
                            i += 2;
                            col += 2;
                            closed = true;
                            break;
                        }
                        i++;
                        col++;
                    }
                    if (!closed) Bad(sl, sc, "block comment is missing its closing */");
                    continue;
                }
                break;
            }
        }

        Tok One()
        {
            char ch = source[i];
            int sl = line;
            int sc = col;
            if (ch == '"' || ch == '\'') return String(ch, sl, sc);
            if (ch == '`') return Template(sl, sc);
            if (ch == '$') Bad(sl, sc, "names cannot contain $");
            if (ch >= '0' && ch <= '9') return Number(sl, sc);
            if (ch == '.' && i + 1 < source.Length && source[i + 1] >= '0' && source[i + 1] <= '9')
                Bad(sl, sc, "numbers need a digit before the decimal point");
            if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || ch == '_') return Ident(sl, sc);
            if (char.IsLetter(ch)) Bad(sl, sc, "names must be plain ASCII");
            string three = i + 2 < source.Length ? source.Substring(i, 3) : "";
            if (three == "===" || three == "!==") return Op(three, sl, sc, 3);
            if (three == "**=" || three == "<<=" || three == ">>=" || three == "&&=" || three == "||=" || three == "??=")
                Bad(sl, sc, three + " is not in the subset");
            string two = i + 1 < source.Length ? source.Substring(i, 2) : "";
            if (two == "**") Bad(sl, sc, "exponentiation is not in the subset");
            if (two == "??") Bad(sl, sc, "nullish coalescing is not in the subset; use if / else");
            if (two == "?.") Bad(sl, sc, "optional chaining is not in the subset");
            if (two == "<<" || two == ">>" || two == "&^") Bad(sl, sc, "bitwise operators are not in the subset");
            if (two == "==" || two == "!=" || two == "<=" || two == ">=" || two == "&&" || two == "||" || two == "++" || two == "--" || two == "+=" || two == "-=" || two == "*=" || two == "/=" || two == "%=" || two == "=>")
                return Op(two, sl, sc, 2);
            if ("&|^~".IndexOf(ch) >= 0) Bad(sl, sc, "bitwise operators are not in the subset");
            if ("(){}[],;:.?+-*/%<>=!".IndexOf(ch) >= 0)
            {
                i++;
                col++;
                Tok tok = new Tok("op", sl, sc);
                tok.Text = ch.ToString();
                return tok;
            }
            Bad(sl, sc, "unexpected character '" + ch + "'");
            return null;
        }

        Tok Op(string text, int sl, int sc, int n)
        {
            i += n;
            col += n;
            Tok tok = new Tok("op", sl, sc);
            tok.Text = text;
            return tok;
        }

        Tok Ident(int sl, int sc)
        {
            int start = i;
            i++;
            col++;
            while (i < source.Length)
            {
                char ch = source[i];
                if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == '_')
                {
                    i++;
                    col++;
                    continue;
                }
                if (ch == '$') Bad(line, col, "names cannot contain $");
                break;
            }
            string word = source.Substring(start, i - start);
            if (word.Length > 256) Bad(sl, sc, "that name is too long");
            string kind;
            if (TsWords.Contains(word)) kind = word;
            else kind = "ident";
            Tok tok = new Tok(kind, sl, sc);
            tok.Text = word;
            return tok;
        }

        Tok Number(int sl, int sc)
        {
            if (source[i] == '0' && i + 1 < source.Length)
            {
                char nxt = source[i + 1];
                if (nxt == 'x' || nxt == 'X') Bad(sl, sc, "hexadecimal numbers are not in the subset");
                if (nxt == 'b' || nxt == 'B') Bad(sl, sc, "binary numbers are not in the subset");
                if (nxt == 'o' || nxt == 'O') Bad(sl, sc, "octal numbers are not in the subset");
            }
            int start = i;
            while (i < source.Length && source[i] >= '0' && source[i] <= '9') { i++; col++; }
            bool frac = false;
            if (i < source.Length && source[i] == '_') Bad(sl, sc, "numeric separators are not in the subset");
            if (i < source.Length && source[i] == '.' && i + 1 < source.Length && source[i + 1] >= '0' && source[i + 1] <= '9')
            {
                frac = true;
                i++;
                col++;
                while (i < source.Length && source[i] >= '0' && source[i] <= '9') { i++; col++; }
            }
            else if (i < source.Length && source[i] == '.')
                Bad(line, col, "numbers need a digit after the decimal point");
            bool exp = false;
            if (i < source.Length && (source[i] == 'e' || source[i] == 'E'))
            {
                exp = true;
                i++;
                col++;
                if (i < source.Length && (source[i] == '+' || source[i] == '-')) { i++; col++; }
                int expStart = i;
                while (i < source.Length && source[i] >= '0' && source[i] <= '9') { i++; col++; }
                if (i == expStart) Bad(sl, sc, "exponent is missing its digits");
            }
            if (i < source.Length && (source[i] == 'n' || source[i] == 'N'))
                Bad(sl, sc, "bigint is not in the subset");
            string raw = source.Substring(start, i - start);
            if (raw.Length > 1 && raw[0] == '0' && raw[1] >= '0' && raw[1] <= '9')
                Bad(sl, sc, "leading zeros are not in the subset");
            double value;
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || double.IsInfinity(value) || double.IsNaN(value))
                Bad(sl, sc, "that number is too large");
            if (!frac && !exp)
            {
                string back = value.ToString("0", CultureInfo.InvariantCulture);
                if (back != raw) Bad(sl, sc, "that number is too large");
            }
            Tok tok = new Tok("number", sl, sc);
            tok.Whole = !frac && !exp && value >= int.MinValue && value <= int.MaxValue && value == Math.Floor(value);
            if (!exp) tok.Text = raw;
            else tok.Text = Spell(value);
            return tok;
        }

        static string Spell(double value)
        {
            if (value == Math.Floor(value) && Math.Abs(value) < 1e15)
                return ((long)value).ToString(CultureInfo.InvariantCulture);
            string text = value.ToString("R", CultureInfo.InvariantCulture);
            if (text.IndexOf('E') < 0 && text.IndexOf('e') < 0) return text;
            text = value.ToString("0.################", CultureInfo.InvariantCulture);
            return text;
        }

        Tok String(char quote, int sl, int sc)
        {
            i++;
            col++;
            StringBuilder buf = new StringBuilder();
            while (i < source.Length)
            {
                char ch = source[i];
                if (ch == '\n') Bad(sl, sc, "string runs past the end of the line");
                if (ch == quote) { i++; col++; Tok tok = new Tok("string", sl, sc); tok.Text = buf.ToString(); return tok; }
                if (ch == '\\')
                {
                    char got;
                    if (ReadEscape(out got, false, sl, sc)) buf.Append(got);
                    continue;
                }
                buf.Append(ch);
                i++;
                col++;
            }
            Bad(sl, sc, "string is missing its closing quote");
            return null;
        }

        bool ReadEscape(out char got, bool template, int sl, int sc)
        {
            got = '\0';
            i++;
            col++;
            if (i >= source.Length) Bad(sl, sc, "broken escape in string");
            char esc = source[i];
            if (esc == '\n')
            {
                i++;
                line++;
                col = 1;
                return false;
            }
            i++;
            col++;
            if (esc == 'n') { got = '\n'; return true; }
            if (esc == 'r') { got = '\r'; return true; }
            if (esc == 't') { got = '\t'; return true; }
            if (esc == '\\' || esc == '"' || esc == '\'' || esc == '`') { got = esc; return true; }
            if (esc == '$' && template) { got = '$'; return true; }
            if (esc == '0') { got = '\0'; return true; }
            if (esc == 'u') { got = (char)Hex(sl, sc, 4); return true; }
            if (esc == 'x') { got = (char)Hex(sl, sc, 2); return true; }
            if (esc == '/') { got = '/'; return true; }
            Bad(sl, sc, "unknown escape in string");
            return false;
        }

        int Hex(int sl, int sc, int count)
        {
            int code = 0;
            for (int n = 0; n < count; n++)
            {
                if (i >= source.Length) Bad(sl, sc, "broken unicode escape");
                char h = source[i];
                int digit = 0;
                if (h >= '0' && h <= '9') digit = h - '0';
                else if (h >= 'a' && h <= 'f') digit = h - 'a' + 10;
                else if (h >= 'A' && h <= 'F') digit = h - 'A' + 10;
                else Bad(sl, sc, "broken unicode escape");
                code = (code << 4) + digit;
                i++;
                col++;
            }
            return code;
        }

        Tok Template(int sl, int sc)
        {
            i++;
            col++;
            Tok tok = new Tok("template", sl, sc);
            tok.Parts = new List<Piece>();
            StringBuilder buf = new StringBuilder();
            while (i < source.Length)
            {
                char ch = source[i];
                if (ch == '`')
                {
                    i++;
                    col++;
                    Piece done = new Piece();
                    done.Text = buf.ToString();
                    tok.Parts.Add(done);
                    return tok;
                }
                if (ch == '$' && i + 1 < source.Length && source[i + 1] == '{')
                {
                    Piece text = new Piece();
                    text.Text = buf.ToString();
                    tok.Parts.Add(text);
                    buf.Clear();
                    i += 2;
                    col += 2;
                    int el = line;
                    int ec = col;
                    string expr = Balanced(sl, sc);
                    Piece hole = new Piece();
                    hole.IsExpr = true;
                    hole.Tokens = new Scanner(expr, file) { line = el, col = ec }.Scan();
                    tok.Parts.Add(hole);
                    continue;
                }
                if (ch == '\\')
                {
                    char got;
                    if (ReadEscape(out got, true, sl, sc)) buf.Append(got);
                    continue;
                }
                if (ch == '\n') { buf.Append('\n'); i++; line++; col = 1; continue; }
                buf.Append(ch);
                i++;
                col++;
            }
            Bad(sl, sc, "template is missing its closing backtick");
            return null;
        }

        string Balanced(int sl, int sc)
        {
            int start = i;
            int depth = 1;
            while (i < source.Length && depth > 0)
            {
                char ch = source[i];
                if (ch == '"' || ch == '\'' || ch == '`') { SkipQuoted(ch, sl, sc); continue; }
                if (ch == '/' && i + 1 < source.Length && (source[i + 1] == '/' || source[i + 1] == '*'))
                {
                    Skip();
                    continue;
                }
                if (ch == '{') depth++;
                if (ch == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        string expr = source.Substring(start, i - start);
                        i++;
                        col++;
                        return expr;
                    }
                }
                if (ch == '\n') { i++; line++; col = 1; continue; }
                i++;
                col++;
            }
            Bad(sl, sc, "template expression is missing }");
            return "";
        }

        void SkipQuoted(char quote, int sl, int sc)
        {
            i++;
            col++;
            while (i < source.Length)
            {
                char ch = source[i];
                if (ch == '\\')
                {
                    i++;
                    col++;
                    if (i < source.Length)
                    {
                        if (source[i] == '\n') { i++; line++; col = 1; continue; }
                        i++;
                        col++;
                    }
                    continue;
                }
                if (ch == '\n' && quote != '`') Bad(sl, sc, "string runs past the end of the line");
                if (ch == '\n') { i++; line++; col = 1; continue; }
                i++;
                col++;
                if (ch == quote) return;
            }
            Bad(sl, sc, "string is missing its closing quote");
        }
    }

    static readonly HashSet<string> TsWords = new HashSet<string>(new string[] {
        "break", "case", "catch", "class", "const", "continue", "debugger", "default", "delete", "do",
        "else", "enum", "export", "extends", "false", "finally", "for", "function", "if", "import",
        "in", "instanceof", "interface", "let", "new", "null", "return", "static", "super", "switch",
        "this", "throw", "true", "try", "typeof", "var", "void", "while", "with",
        "async", "await", "yield", "implements", "package", "private", "protected", "public",
        "declare", "namespace", "module"
    });

    static readonly HashSet<string> VireWords = new HashSet<string>(new string[] {
        "define", "with", "end", "let", "be", "say", "while", "if", "else", "return",
        "and", "or", "not", "true", "false", "for", "in", "at", "put", "into",
        "try", "miss", "stop", "skip", "none", "now", "use", "need"
    });

    static readonly Dictionary<string, int> BuiltinArity = new Dictionary<string, int> {
        { "args", 0 }, { "bytes", 0 }, { "ticks", 0 }, { "linux", 0 }, { "clock_unix", 0 },
        { "screen", 0 }, { "marks", 0 }, { "show", 0 }, { "clear", 0 }, { "term", 0 }, { "now", 0 },
        { "length", 1 }, { "text", 1 }, { "number", 1 }, { "read", 1 }, { "keys", 1 }, { "kind", 1 },
        { "abs", 1 }, { "lower", 1 }, { "upper", 1 }, { "drop", 1 }, { "sort", 1 }, { "escape", 1 },
        { "files", 1 }, { "folders", 1 }, { "exists", 1 }, { "erase", 1 }, { "json", 1 }, { "parse", 1 },
        { "round", 1 }, { "pick", 1 }, { "halt", 1 }, { "hash", 1 }, { "digest", 1 }, { "hex", 1 },
        { "chr", 1 }, { "shl8", 1 }, { "getenv", 1 }, { "fetch", 1 }, { "fetch_bytes", 1 }, { "os_random", 1 },
        { "push", 2 }, { "has", 2 }, { "join", 2 }, { "min", 2 }, { "max", 2 }, { "split", 2 },
        { "find", 2 }, { "span", 2 }, { "write", 2 }, { "begins", 2 }, { "ends", 2 }, { "copy", 2 },
        { "append", 2 }, { "idiv", 2 }, { "extend", 2 }, { "hmac", 2 },
        { "slice", 3 }, { "replace", 3 }
    };
}
