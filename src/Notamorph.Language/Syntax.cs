using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Notamorph.Language;

public enum DiagnosticCategory { Syntax, MiniNotation, Name, Type, Argument, Limit }

public sealed class ScoreException : Exception
{
    public int Line { get; }
    public int Column { get; }
    public DiagnosticCategory Category { get; }

    internal ScoreException(string source, int offset, DiagnosticCategory category, string message) : base(message)
    {
        Category = category;
        int line = 1, column = 1;
        for (int i = 0; i < offset; i++)
        {
            if (source[i] == '\r' || source[i] == '\n')
            {
                if (source[i] == '\r' && i + 1 < offset && source[i+1] == '\n') i++;
                line++;
                column = 1;
            }
            else column++;
        }
        Line = line;
        Column = column;
    }
}

internal enum Kind { Name, Number, Text, Symbol, End }
internal sealed class Token
{
    public readonly Kind Kind;
    public readonly string Value;
    public readonly int Offset;
    public Token(Kind kind, string value, int offset) { Kind = kind; Value = value; Offset = offset; }
}

internal static class Lexer
{
    internal static List<Token> Scan(string s)
    {
        var result = new List<Token>();
        for (int i = 0; i < s.Length;)
        {
            int start = i;
            char ch = s[i++];
            if (char.IsWhiteSpace(ch)) continue;
            if (ch == '/' && i < s.Length && s[i] == '/')
            {
                while (i < s.Length && s[i] != '\n' && s[i] != '\r') i++;
                continue;
            }
            if (ch == '/' && i < s.Length && s[i] == '*')
            {
                int end = s.IndexOf("*/", i + 1, StringComparison.Ordinal);
                if (end < 0) throw new ScoreException(s, start, DiagnosticCategory.Syntax, "Unclosed block comment.");
                i = end + 2;
                continue;
            }
            Kind kind;
            if (char.IsLetter(ch) || ch == '_' || ch == '$')
            {
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_' || s[i] == '$')) i++;
                kind = Kind.Name;
            }
            else if (char.IsDigit(ch) || ch == '.' && i < s.Length && char.IsDigit(s[i]))
            {
                while (i < s.Length && char.IsDigit(s[i])) i++;
                if (ch != '.' && i + 1 < s.Length && s[i] == '.' && char.IsDigit(s[i+1]))
                {
                    i++;
                    while (i < s.Length && char.IsDigit(s[i])) i++;
                }
                kind = Kind.Number;
            }
            else if (ch == '"' || ch == '\'')
            {
                var value = new StringBuilder();
                while (i < s.Length && s[i] != ch)
                {
                    if (s[i] == '\\')
                    {
                        i++;
                        if (i == s.Length || (s[i] != ch && s[i] != '\\'))
                            throw new ScoreException(s, i-1, DiagnosticCategory.Syntax, "Invalid string escape.");
                    }
                    value.Append(s[i++]);
                }
                if (i == s.Length) throw new ScoreException(s, start, DiagnosticCategory.Syntax, "Unclosed string.");
                i++;
                result.Add(new Token(Kind.Text, value.ToString(), start));
                continue;
            }
            else if ("():;,.+-*/=".IndexOf(ch) >= 0)
            {
                if (ch == '=' && i < s.Length && s[i] == '>') i++;
                kind = Kind.Symbol;
            }
            else throw new ScoreException(s, start, DiagnosticCategory.Syntax, "Unexpected character '" + ch + "'.");
            result.Add(new Token(kind, s.Substring(start, i-start), start));
        }
        result.Add(new Token(Kind.End, "", s.Length));
        return result;
    }
}

internal enum Form { Literal, Name, Binary, Call, Lambda, Negate }
internal sealed class Expr
{
    internal readonly Form Form;
    internal readonly Token Token;
    internal readonly Expr? Receiver;
    internal readonly Expr[] Args;
    internal readonly int Height;
    internal Expr(Form form, Token token, Expr? receiver, params Expr[] args)
    {
        Form = form; Token = token; Receiver = receiver; Args = args;
        Height = 1 + Math.Max(receiver?.Height ?? 0, args.Length == 0 ? 0 : args.Max(a => a.Height));
    }
}

internal enum StatementKind { Binding, Track, Expression }
internal sealed class Statement
{
    internal readonly StatementKind Kind;
    internal readonly Token Name;
    internal readonly Expr Value;
    internal Statement(StatementKind kind, Token name, Expr value) { Kind = kind; Name = name; Value = value; }
}

internal sealed class Parser
{
    private readonly string source;
    private readonly List<Token> tokens;
    private int pos, depth;
    private Token Current => tokens[pos];
    private ScoreException Error(string text) => new ScoreException(source, Current.Offset, DiagnosticCategory.Syntax, text);
    internal Parser(string source) { this.source = source; tokens = Lexer.Scan(source); }
    private bool At(string symbol) => Current.Kind == Kind.Symbol && Current.Value == symbol;
    private bool Take(string symbol) { if (!At(symbol)) return false; pos++; return true; }
    private void Require(string symbol) { if (!Take(symbol)) throw Error("Expected '" + symbol + "'."); }
    private Token Name()
    {
        if (Current.Kind != Kind.Name) throw Error("Expected an identifier.");
        return tokens[pos++];
    }

    internal IEnumerable<Statement> Statements()
    {
        while (Current.Kind != Kind.End)
        {
            if (Take(";")) continue;
            var start = Current;
            var kind = StatementKind.Expression;
            if (Current.Kind == Kind.Name && Current.Value == "let")
            {
                pos++;
                start = Name();
                Require("=");
                kind = StatementKind.Binding;
            }
            else if (Current.Kind == Kind.Name && tokens[pos+1].Kind == Kind.Symbol && tokens[pos+1].Value == ":")
            {
                pos += 2;
                kind = StatementKind.Track;
            }
            yield return new Statement(kind, start, Expression());
        }
    }

    private Expr Expression(int precedence = 0)
    {
        if (++depth > 64) throw new ScoreException(source, Current.Offset, DiagnosticCategory.Limit, "Expression nesting limit exceeded.");
        var token = Current;
        Expr expr;
        if (Take("(")) { expr = Expression(); Require(")"); }
        else if (Take("-")) expr = new Expr(Form.Negate, token, null, Expression(3));
        else if (Current.Kind == Kind.Number || Current.Kind == Kind.Text)
        {
            pos++;
            expr = new Expr(Form.Literal, token, null);
        }
        else if (Current.Kind == Kind.Name)
        {
            pos++;
            if (Take("=>")) expr = new Expr(Form.Lambda, token, null, Expression());
            else if (At("(")) expr = Call(token, null);
            else expr = new Expr(Form.Name, token, null);
        }
        else throw Error("Expected an expression.");
        while (true)
        {
            if (Take(".")) expr = Call(Name(), expr);
            else
            {
                int level = At("+") || At("-") ? 1 : At("*") || At("/") ? 2 : 0;
                if (level <= precedence) break;
                var op = tokens[pos++];
                expr = new Expr(Form.Binary, op, null, expr, Expression(level));
            }
            if (expr.Height > 64) throw new ScoreException(source, expr.Token.Offset, DiagnosticCategory.Limit, "Expression nesting limit exceeded.");
        }
        depth--;
        if (expr.Height > 64) throw new ScoreException(source, token.Offset, DiagnosticCategory.Limit, "Expression nesting limit exceeded.");
        return expr;
    }

    private Expr Call(Token name, Expr? receiver)
    {
        Require("(");
        var args = new List<Expr>();
        if (!At(")"))
        {
            do { args.Add(Expression()); } while (Take(","));
        }
        Require(")");
        return new Expr(Form.Call, name, receiver, args.ToArray());
    }
}
