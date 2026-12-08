using System.IO;
using System.Linq;
using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.Data.Tests;

/// <summary>
/// <see cref="ProtectionBuffs.Classify"/> 의 코드 규칙을 <b>출하 buff.json</b> 에 대 본다. 데이터마인이 코드 체계를
/// 바꾸거나 같은 계열에 새 후속 효과를 넣으면, 무적 화면 효과가 조용히 틀리기 전에 여기서 깨진다.
/// </summary>
public sealed class ProtectionBuffsShippedCatalogTests
{
    private static List<Buff> ShippedBuffs()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "Assets", "json", "buff.json");
            if (File.Exists(candidate))
            {
                return ReferenceJson.LoadBuffs(candidate);
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Assets/json/buff.json not found above " + AppContext.BaseDirectory);
    }

    [Theory]
    [InlineData(ProtectionFamily.Salvation, "구원", "무효화")]
    [InlineData(ProtectionFamily.Barrier, "결계의 주문", "생명력 고정")]
    [InlineData(ProtectionFamily.Tenacity, "근성", "무효화")]
    public void Every_classified_code_is_the_named_protection_itself(ProtectionFamily family, string name, string effectWord)
    {
        List<Buff> hits = ShippedBuffs().Where(b => ProtectionBuffs.Classify(b.Code) == family).ToList();

        Assert.NotEmpty(hits);
        Assert.All(hits, b =>
        {
            Assert.Equal(name, b.Name);
            Assert.Contains(effectWord, b.Summary);
        });
    }

    [Theory]
    [InlineData(1727, ProtectionFamily.Salvation)]
    [InlineData(1844, ProtectionFamily.Barrier)]
    [InlineData(1138, ProtectionFamily.Tenacity)]
    public void Every_unclassified_code_in_the_family_is_not_an_invulnerability(int prefix, ProtectionFamily family)
    {
        // 같은 접두 안에서 규칙이 버린 코드는 전부 후속 피해 내성이거나 이름 없는 내부 효과여야 한다.
        List<Buff> rejected = ShippedBuffs()
            .Where(b => b.Code / 100_000 == prefix && ProtectionBuffs.Classify(b.Code) != family)
            .ToList();

        Assert.All(rejected, b =>
        {
            Assert.DoesNotContain("무효화", b.Summary);
            Assert.DoesNotContain("생명력 고정", b.Summary);
        });
    }

    [Fact]
    public void Shipped_codes_named_in_the_feature_are_classified_as_expected()
    {
        Assert.Equal(ProtectionFamily.Salvation, ProtectionBuffs.Classify(172700001));
        Assert.Equal(ProtectionFamily.Salvation, ProtectionBuffs.Classify(172700401));
        Assert.Equal(ProtectionFamily.Barrier, ProtectionBuffs.Classify(184400001));
        Assert.Equal(ProtectionFamily.Barrier, ProtectionBuffs.Classify(184400501));
        Assert.Equal(ProtectionFamily.Tenacity, ProtectionBuffs.Classify(113800001));
        Assert.Equal(ProtectionFamily.Tenacity, ProtectionBuffs.Classify(113800501));

        Assert.Equal(ProtectionFamily.None, ProtectionBuffs.Classify(ProtectionBuffs.TenacityAftermathCode));
        Assert.Equal(ProtectionFamily.None, ProtectionBuffs.Classify(184400271)); // [피해 내성]
        Assert.Equal(ProtectionFamily.None, ProtectionBuffs.Classify(172701471));
        Assert.Equal(ProtectionFamily.None, ProtectionBuffs.Classify(17270000)); // base 코드는 원본이 아니다
    }
}
