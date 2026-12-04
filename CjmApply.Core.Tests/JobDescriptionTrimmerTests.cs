using CjmApply.Core.Parsing;
using Xunit;

namespace CjmApply.Core.Tests;

public class JobDescriptionTrimmerTests
{
    [Fact]
    public void Trim_KeepsRequirements_AndDropsEeoAndBenefits()
    {
        var input = """
            About the role
            Build and ship platform services across multiple product lines with clear ownership.

            Responsibilities
            - Lead engineers on delivery of customer-facing features
            - Own roadmaps and partner closely with Product and Design
            - Coach teammates on quality, testing, and operational excellence
            - Drive iterative improvements in engineering practices

            Requirements
            - 8+ years experience building production software
            - Strong C# and SQL with cloud deployment experience
            - Demonstrated ability to mentor and grow engineers
            - Comfortable balancing support work with new development

            Benefits
            - Medical, dental, vision
            - 401(k) matching
            - Unlimited PTO
            - Free snacks and games

            About us
            We are a global company transforming healthcare with AI-powered workflows.

            Equal Opportunity
            We are an Equal Opportunity Employer. All qualified applicants will receive consideration.
            """;

        var trimmed = JobDescriptionTrimmer.Trim(input);

        Assert.NotNull(trimmed);
        Assert.Contains("Lead engineers", trimmed);
        Assert.Contains("Strong C# and SQL", trimmed);
        Assert.DoesNotContain("401(k)", trimmed);
        Assert.DoesNotContain("transforming healthcare", trimmed);
        Assert.DoesNotContain("Equal Opportunity Employer", trimmed);
        Assert.True(trimmed!.Length < input.Length);
        Assert.True(trimmed.Length >= input.Length * 0.40);
    }

    [Fact]
    public void Trim_KeepsPayLineNearEeoText()
    {
        var input = """
            Position Summary:
            Manage the chapters of Software Engineers who design and implement SaaS solutions.
            Work closely with Product and Technology stakeholders to drive iterative improvements.

            Essential Job Functions:
            • Balance partner focus and skill sets across multiple projects
            • Be an agile champion guiding investable stories
            • Provide coaching, mentoring, and support to direct reports
            • Manage remote teams and build a one-team culture
            • Establish and communicate application development best practices

            Position Requirements:
            • BS in Computer Science, Computer Engineering or related discipline with minimum of 8 years of related experience
            • A minimum of 3 years of experience managing software engineers
            • Passionate about building a strong software engineering team
            • Demonstrated Agile experience and ability to influence multi-location teams
            • Expert level knowledge of at least 3 of: Kafka, Kubernetes, Angular, .NET Core, SQL

            At Contoso we are dedicated to creating a workplace that is equitable, inclusive, and inspiring for every employee. In an effort to provide greater transparency, we are sharing the base salary range for this position. The position is also eligible for a yearly bonus. Final salary is based on a number of factors including market location, job-related knowledge, education/training, certifications, key skills, experience, internal peer equity as well as business considerations.
            The anticipated base pay range for this position is :: $149,000 USD - $175,000 USD
            Contoso provides equal employment opportunities to all employees and applicants for employment and prohibits discrimination and harassment of any type without regard to race, color, religion, age, sex, national origin, disability status, genetics, protected veteran status, sexual orientation, gender identity or expression, or any other characteristic protected by federal, state, or local laws.

            Contoso participates in the E-Verify program. Learn more about the E-Verify program here: https://www.e-verify.gov/
            #LI-Remote
            """;

        var trimmed = JobDescriptionTrimmer.Trim(input);

        Assert.NotNull(trimmed);
        Assert.Contains("$149,000 USD - $175,000 USD", trimmed);
        Assert.Contains("managing software engineers", trimmed);
        Assert.DoesNotContain("E-Verify", trimmed);
        Assert.DoesNotContain("#LI-Remote", trimmed);
        Assert.DoesNotContain("prohibits discrimination", trimmed);
        Assert.True(trimmed!.Length >= input.Length * 0.40);
    }

    [Fact]
    public void Trim_RemovesBenefitsPerksAndCompanyBoilerplate()
    {
        var input = """
            About Contoso

            Contoso builds logistics software for carriers and brokers worldwide with offices in many regions.

            About the role
            Manage a chapter of software engineers delivering SaaS products for the transportation industry.
            Partner with Product to plan sprints, releases, and development activities across locations.

            What you'll do
            - Coach engineers on technical and non-technical growth
            - Partner with Product on sprint planning and delivery
            - Track progress against milestones and keep stakeholders updated
            - Lead root-cause analysis for customer-facing technology problems
            - Champion engineering and operational excellence goals

            Qualifications
            - 3+ years managing software engineers in a product organization
            - Experience with .NET and Angular in production systems
            - Demonstrated Agile experience and remote-team leadership
            - Strong written and verbal communication with executives

            What we offer
            - Medical, dental, vision
            - 401(k) with match
            - Unlimited PTO
            - Free snacks
            - Parental leave and wellness stipends

            Our mission
            Move the world of freight forward together with one team mindset.
            """;

        var trimmed = JobDescriptionTrimmer.Trim(input);

        Assert.NotNull(trimmed);
        Assert.Contains("Manage a chapter", trimmed);
        Assert.Contains("Coach engineers", trimmed);
        Assert.Contains(".NET and Angular", trimmed);
        Assert.DoesNotContain("Free snacks", trimmed);
        Assert.DoesNotContain("401(k)", trimmed);
        Assert.DoesNotContain("Move the world of freight", trimmed);
        Assert.DoesNotContain("logistics software for carriers", trimmed);
        Assert.True(trimmed!.Length >= input.Length * 0.40);
    }

    [Fact]
    public void Trim_DropsLargeBenefitsBlock_WhileKeepingRole()
    {
        // Keep-block must stay >= 40% of the full JD so the floor does not restore benefits.
        var role = string.Join('\n', Enumerable.Range(1, 60).Select(i => $"Duty line {i}: deliver customer value with quality and ownership."));
        var boilerplate = string.Join(
            '\n',
            Enumerable.Range(1, 50).Select(i => $"Benefits item {i}: unlimited snack tier {i}."));
        var input = "About the role\n" + role + "\n\nBenefits\n" + boilerplate;

        var trimmed = JobDescriptionTrimmer.Trim(input);
        Assert.NotNull(trimmed);
        Assert.Contains("Duty line 1", trimmed);
        Assert.DoesNotContain("unlimited snack tier 1", trimmed);
        Assert.True(trimmed!.Length < input.Length);
        Assert.True(trimmed.Length >= input.Length * 0.40);
    }

    [Fact]
    public void Trim_FortyPercentFloor_ReturnsOriginal_WhenResultWouldBeTooSmall()
    {
        // Keep a tiny role block; drop a large EEO-only tail via standalone filters.
        // Without the floor the result would be << 40% of input.
        var keep = "Requirements\n- Know C#\n";
        var drop = string.Join(
            '\n',
            Enumerable.Range(1, 40).Select(i =>
                $"We are an equal opportunity employer statement padding line {i} with extra words."));
        var input = keep + drop;

        Assert.True(keep.Length < input.Length * 0.40);

        var trimmed = JobDescriptionTrimmer.Trim(input);
        Assert.Equal(JobDescriptionTrimmer.Normalize(input), trimmed);
    }
}
