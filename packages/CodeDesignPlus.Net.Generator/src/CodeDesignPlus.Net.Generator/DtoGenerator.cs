using CodeDesignPlus.Net.Generator.Attributes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using System.Linq;
using System.Xml.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeDesignPlus.Net.Generator
{
    /// <summary>
    /// Source generator for creating DTO classes.
    /// </summary>
    /// <remarks>https://andrewlock.net/series/creating-a-source-generator/</remarks>
    [Generator(LanguageNames.CSharp)]
    public class DtoGenerator : IIncrementalGenerator
    {
        private const string PATTERN = @"(Comman?d?s?)$";

        /// <summary>
        /// Initializes the generator.
        /// </summary>
        /// <param name="context">The generator initialization context.</param>
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            IncrementalValuesProvider<INamedTypeSymbol> commands = context.SyntaxProvider
             .CreateSyntaxProvider(
                 predicate: static (syntaxNode, _) => FilterItems(syntaxNode),
                 transform: static (ctx, _) => GetClassWithDtoGeneratorAttribute(ctx)
             )
             .Where(static m => m is not null)
             .Select(static (m, _) => m!);

            context.RegisterSourceOutput(commands, static (context, command) => GenerateDto(context, command));
        }

        /// <summary>
        /// Filter the items that will be processed by the generator
        /// </summary>
        /// <param name="syntaxNode">The syntax node to filter</param>
        /// <returns>True if the syntax node is a class or record decorated with the DtoGenerator attribute, false otherwise</returns>
        public static bool FilterItems(SyntaxNode syntaxNode)
        {
            if(syntaxNode is RecordDeclarationSyntax recordDeclaration && recordDeclaration.AttributeLists.Count > 0)
                return true;

            if (syntaxNode is ClassDeclarationSyntax classDeclaration && classDeclaration.AttributeLists.Count > 0)
                return true;

            return false;
        }

        /// <summary>
        /// Obtains the class if it is decorated with the DtoGenerator Attribute
        /// </summary>
        /// <param name="ctx">The GeneratorSyntaxContext to use</param>
        /// <returns>The INamedTypeSymbol if the class is decorated with the DtoGenerator attribute, null otherwise</returns>
        private static INamedTypeSymbol GetClassWithDtoGeneratorAttribute(GeneratorSyntaxContext ctx)
        {
            if (ctx.Node is ClassDeclarationSyntax classDeclarationSyntax) {
                if (ctx.SemanticModel.GetDeclaredSymbol(classDeclarationSyntax) is not INamedTypeSymbol namedTypeSymbol)
                    return null;

                if (!namedTypeSymbol.GetAttributes().Any(attr => attr.AttributeClass?.Name == nameof(DtoGeneratorAttribute)))
                    return null;

                return namedTypeSymbol;
            }

            if (ctx.Node is RecordDeclarationSyntax recordDeclarationSyntax)
            {
                if (ctx.SemanticModel.GetDeclaredSymbol(recordDeclarationSyntax) is not INamedTypeSymbol namedTypeSymbol)
                    return null;

                if (!namedTypeSymbol.GetAttributes().Any(attr => attr.AttributeClass?.Name == nameof(DtoGeneratorAttribute)))
                    return null;

                return namedTypeSymbol;
            }

            return null;
        }

        /// <summary>
        /// Generates the DTO class from the command class
        /// </summary>
        /// <param name="context">Context for the source generation</param>
        /// <param name="command">The command class to generate the DTO</param>
        private static void GenerateDto(SourceProductionContext context, INamedTypeSymbol command)
        {
            var codeBuilder = new StringBuilder();
            var dtoName = command.ContainingType != null ? $"{command.ContainingType.Name}Dto" : Regex.Replace(command.Name, PATTERN, "Dto", RegexOptions.None, System.TimeSpan.FromSeconds(1));
            codeBuilder.AppendLine($"namespace CodeDesignPlus.Microservice.Api.Dtos");
            codeBuilder.AppendLine("{");

            AddTypeDocumentation(codeBuilder, command);

            codeBuilder.AppendLine($"public class {dtoName}");
            codeBuilder.AppendLine("{");
            
            AddProperties(codeBuilder, command);

            codeBuilder.AppendLine("}");
            codeBuilder.AppendLine("}");

            context.AddSource($"{dtoName}.g.cs", SourceText.From(codeBuilder.ToString(), Encoding.UTF8));
        }

        /// <summary>
        /// The elements of the documentation of the command that describe the type and reach the DTO.
        /// </summary>
        private static readonly string[] TypeDocumentation = { "summary", "remarks", "example" };

        /// <summary>
        /// Copies the documentation of the command to the DTO: its <c>summary</c>, its <c>remarks</c> and its
        /// <c>example</c>.
        /// </summary>
        /// <remarks>
        /// The DTO is the body the OpenAPI document describes: without this, the schema of the body had no description
        /// and Scalar showed it as a bare object. The <c>param</c> elements are not copied here; each one goes to its
        /// property.
        /// </remarks>
        /// <param name="codeBuilder">StringBuilder to add the documentation.</param>
        /// <param name="command">The command class to generate the DTO.</param>
        private static void AddTypeDocumentation(StringBuilder codeBuilder, INamedTypeSymbol command)
        {
            var documentation = Parse(command.GetDocumentationCommentXml());

            if (documentation == null)
                return;

            foreach (var name in TypeDocumentation)
                Write(codeBuilder, Trim(documentation.Element(name)), string.Empty);
        }

        /// <summary>
        /// Add the properties to the DTO class
        /// </summary>
        /// <param name="codeBuilder">StringBuilder to add the properties</param>
        /// <param name="command">The command class to generate the DTO</param>
        private static void AddProperties(StringBuilder codeBuilder, INamedTypeSymbol command)
        {
            var properties = command.GetMembers()
                .OfType<IPropertySymbol>()
                .Where(prop => prop.DeclaredAccessibility == Accessibility.Public && !prop.IsStatic && !prop.IsReadOnly && prop.Name != "EqualityContract");

            var commandDocumentation = Parse(command.GetDocumentationCommentXml());

            foreach (var property in properties)
            {
                AddDocumentation(codeBuilder, property, commandDocumentation);

                // El DTO es lo que recibe el controller y lo que describe el Swagger: los atributos de contrato del
                // comando tienen que llegar a él. Sin esto, un [NotMoney] en el comando no lo veía el Swagger y el
                // long quedaba descrito como centavos (regla 74, Kappali pendings/754).
                foreach (var attribute in property.GetAttributes().Where(IsCopiedAttribute))
                    codeBuilder.AppendLine($"\t\t [global::{attribute.AttributeClass.ToDisplayString()}]");

                codeBuilder.AppendLine($"\t\t public {property.Type.ToDisplayString()} {property.Name} {{ get; set; }}");
            }
        }

        /// <summary>
        /// Copies the documentation of a property of the command to the property of the DTO: its <c>summary</c> and its
        /// <c>example</c>.
        /// </summary>
        /// <remarks>
        /// The DTO is what the OpenAPI document describes, and it is generated: without this, its properties had no
        /// description and their examples were <c>"string"</c>. A property of a class is documented on itself; a
        /// property of a positional record, in the <c>param</c> of the record, with its <c>example</c> inside:
        /// <c>&lt;param name="Code"&gt;The code. &lt;example&gt;CC&lt;/example&gt;&lt;/param&gt;</c>. The documentation
        /// exists only when the project generates its XML documentation (<c>GenerateDocumentationFile</c>).
        /// </remarks>
        /// <param name="codeBuilder">StringBuilder to add the documentation.</param>
        /// <param name="property">The property of the command.</param>
        /// <param name="commandDocumentation">The documentation of the command, or <c>null</c>.</param>
        private static void AddDocumentation(StringBuilder codeBuilder, IPropertySymbol property, XElement commandDocumentation)
        {
            var element = Parse(property.GetDocumentationCommentXml());
            var summary = element?.Element("summary");
            var example = element?.Element("example");

            if (summary == null && commandDocumentation != null)
            {
                var param = commandDocumentation.Elements("param").FirstOrDefault(x => (string)x.Attribute("name") == property.Name);

                if (param != null)
                {
                    example = param.Element("example");

                    summary = new XElement("summary", param.Nodes().Where(x => !(x is XElement e && e.Name.LocalName == "example")));
                }
            }

            // The property of a positional record gets the param of the record as its summary, example included.
            var inner = summary?.Element("example");

            if (inner != null)
            {
                example = example ?? new XElement(inner);
                inner.Remove();
            }

            Write(codeBuilder, Trim(summary));
            Write(codeBuilder, example);
        }

        private static void Write(StringBuilder codeBuilder, XElement element, string indent = "\t\t ")
        {
            if (element == null || string.IsNullOrWhiteSpace(element.Value))
                return;

            var xml = element.ToString(SaveOptions.DisableFormatting).Replace("\r\n", "\n");

            foreach (var line in xml.Split('\n'))
                codeBuilder.AppendLine($"{indent}/// {line.Trim()}");
        }

        private static XElement Trim(XElement element)
        {
            if (element?.LastNode is XText last)
                last.Value = last.Value.TrimEnd();

            return element;
        }

        private static XElement Parse(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml))
                return null;

            try
            {
                return XElement.Parse(xml);
            }
            catch (System.Xml.XmlException)
            {
                return null;
            }
        }

        /// <summary>
        /// Los atributos del comando que se copian a la propiedad del DTO.
        /// </summary>
        private static readonly string[] CopiedAttributes =
        {
            "CodeDesignPlus.Net.Core.Abstractions.Attributes.NotMoneyAttribute"
        };

        private static bool IsCopiedAttribute(AttributeData attribute) =>
            attribute.AttributeClass != null && CopiedAttributes.Contains(attribute.AttributeClass.ToDisplayString());
    }
}