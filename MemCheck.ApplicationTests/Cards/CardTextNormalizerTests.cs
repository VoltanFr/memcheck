using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MemCheck.Application.Cards;

[TestClass()]
public class CardTextNormalizerTests
{
    [TestMethod()]
    [DataRow("", "")]
    [DataRow("Already\nnormalized", "Already\nnormalized")]
    [DataRow(" \tFirst\r\nSecond\rThird\nLast  ", "First\nSecond\nThird\nLast")]
    [DataRow("A\u0085B\u2028C\u2029D\fE", "A\nB\nC\nD\nE")]
    [DataRow("Plain\nSingle \nDouble  \nTriple   \nMore      \nEnd", "Plain\nSingle\nDouble  \nTriple  \nMore  \nEnd")]
    [DataRow("A\n \n  \n     \nB", "A\n\n\n\nB")]
    [DataRow("A \r\n  Indented  text   \rB", "A\n  Indented  text  \nB")]
    [DataRow("A\t\nB\u00a0\nC\t \nD", "A\t\nB\u00a0\nC\t\nD")]
    [DataRow("  \r\n     \n  ", "")]
    public void NormalizeReturnsCanonicalText(string input, string expected)
    {
        Assert.AreEqual(expected, CardTextNormalizer.Normalize(input));
    }
    [TestMethod()]
    [DataRow("...\r\nWait...\nEnd...", "…\nWait…\nEnd…")]
    [DataRow("Wait... \r\nNext...   ", "Wait…\nNext…")]
    [DataRow("Wait...  \nMore...    \nEnd", "Wait...  \nMore...  \nEnd")]
    [DataRow("...\rNext...\u2028Last…", "…\nNext…\nLast…")]
    [DataRow(".\n..\n....\n.....\n......", ".\n..\n....\n.....\n......")]
    [DataRow("fn(...args)\n[title](https://example.com/...)\n...Front...", "fn(...args)\n[title](https://example.com/...)\n...Front…")]
    public void NormalizeReplacesOnlyThreeDotsAtLineOrFieldEnd(string input, string expected)
    {
        Assert.AreEqual(expected, CardTextNormalizer.Normalize(input));
    }
    [TestMethod()]
    public void NormalizeIsIdempotent()
    {
        var normalized = CardTextNormalizer.Normalize("  First... \r\n   \r\nSecond...    \n  Third...  ");
        Assert.AreEqual(normalized, CardTextNormalizer.Normalize(normalized));
    }
}
