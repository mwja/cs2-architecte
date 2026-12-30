using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Stats;

namespace Architecte.Core.Tests.Services
{
    public class EducationTests
    {
        private static readonly ServiceType[] Schools = { ServiceTypes.Elementary, ServiceTypes.HighSchool, ServiceTypes.College, ServiceTypes.University };

        private static BuildingConfig School(ServiceType t, int w, int d)
        {
            var c = new BuildingConfig { Id = "edu_" + t.Id, Name = "School", Width = w, Depth = d, Seed = 9 };
            BuildingProfile.SetServiceType(c, t);
            return c;
        }

        [Fact]
        public void FourLevels_InOrder_WithTheirVanillaTemplates()
        {
            Assert.Equal(new[] { 1, 2, 3, 4 }, Schools.Select(s => s.EducationLevel));
            Assert.Equal(new[] { "ElementarySchool02", "HighSchool02", "College01", "University01" }, Schools.Select(s => s.DefaultTemplate));
            Assert.All(Schools, s => Assert.Equal(ServiceKind.Education, s.Kind));
            Assert.All(Schools, s => Assert.Equal("Education", s.ToolbarCategory));
            Assert.All(Schools, s => Assert.False(s.HasVehicles));
            Assert.All(Schools, s => Assert.Contains(s, ServiceTypes.All));
            Assert.Same(ServiceTypes.Elementary, ServiceTypes.Find(ServiceKind.Education, ""));
            Assert.Same(ServiceTypes.University, ServiceTypes.Find(ServiceKind.Education, "university"));
            Assert.All(ServiceTypes.All.Where(t => t.Kind != ServiceKind.Education), t => Assert.Equal(0, t.EducationLevel));
        }

        [Fact]
        public void ShortcutTiles_SitAfterTheirLevelsVanillaSchools()
        {
            // vanilla priorities (game 1.7.0f1): elementary 0..81, high school 100..192, college 200..201, university 300..410
            Assert.InRange(ServiceTypes.Elementary.ShortcutPriority!.Value, 82, 99);
            Assert.InRange(ServiceTypes.HighSchool.ShortcutPriority!.Value, 193, 199);
            Assert.InRange(ServiceTypes.College.ShortcutPriority!.Value, 202, 299);
            Assert.Null(ServiceTypes.University.ShortcutPriority); // last
            Assert.Null(ServiceTypes.Police.ShortcutPriority);
        }

        [Fact]
        public void SchoolConfigs_RoundTrip_AndValidate()
        {
            foreach (var t in Schools)
            {
                var c = School(t, 6, 5);
                Assert.Empty(BuildingConfigSerializer.Validate(c));
                var json = BuildingConfigSerializer.ToJson(c);
                Assert.Contains("\"Education\"", json);
                var back = BuildingConfigSerializer.FromJson(json);
                Assert.Same(t, BuildingProfile.ServiceTypeOf(back));
                Assert.Same(t, BuildingProfile.ServiceTypeOf(ShareCode.Decode(ShareCode.Encode(c))));
            }
        }

        [Theory]
        [InlineData(4, 4)]
        [InlineData(8, 6)]
        [InlineData(16, 12)]
        public void Schools_Generate_WithFloorAreaScaling(int w, int d)
        {
            foreach (var t in Schools)
            {
                var g = new BuildingGenerator().Generate(School(t, w, d));
                Assert.False(LayoutValidator.HasErrors(g.LayoutIssues), t.Id);
                Assert.Single(g.Geometries);
                Assert.True(g.FloorArea > 0, t.Id);
                var raw = ServiceScaling.RawRatio(t, w, d, g.FloorArea, t.TemplateLotWidth, t.TemplateLotDepth);
                var r = ServiceScaling.Ratio(t, w, d, g.FloorArea, t.TemplateLotWidth, t.TemplateLotDepth);
                Assert.InRange(r, ServiceTypes.EducationMinRatio, ServiceScaling.MaxRatio);
                if (raw >= ServiceTypes.EducationMinRatio && raw <= ServiceScaling.MaxRatio) Assert.Equal(raw, r, 5);
            }
        }

        [Fact]
        public void SmallSchool_GetsFewerStudents_ThanABigOne()
        {
            var t = ServiceTypes.Elementary;
            float Ratio(int w, int d)
            {
                var g = new BuildingGenerator().Generate(School(t, w, d));
                return ServiceScaling.Ratio(t, w, d, g.FloorArea, t.TemplateLotWidth, t.TemplateLotDepth);
            }
            var small = Ratio(3, 3);
            var big = Ratio(8, 6);
            Assert.True(small < big, $"{small} vs {big}");
            Assert.True(small < ServiceScaling.MinRatio, "a 3x3 school is under half of ElementarySchool02: " + small);
            // 400 vanilla students x r
            Assert.InRange(ServiceScaling.Scale(400, small), 40, 199);
        }

        [Fact]
        public void MinRatio_PerType()
        {
            Assert.Equal(ServiceTypes.EducationMinRatio, ServiceScaling.MinFor(ServiceTypes.College));
            Assert.Equal(ServiceScaling.MinRatio, ServiceScaling.MinFor(ServiceTypes.Fire));
            Assert.Equal(ServiceScaling.PlantMinRatio, ServiceScaling.MinFor(ServiceTypes.Solar));
        }
    }
}
