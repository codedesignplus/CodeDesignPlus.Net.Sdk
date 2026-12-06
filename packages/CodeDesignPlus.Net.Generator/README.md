# CodeDesignPlus.Net.Generator

[![Quality Gate Status](https://sonarcloud.io/api/project_badges/measure?project=CodeDesignPlus.Net.Generator&metric=alert_status)](https://sonarcloud.io/summary/new_code?id=CodeDesignPlus.Net.Generator)
[![Bugs](https://sonarcloud.io/api/project_badges/measure?project=CodeDesignPlus.Net.Generator&metric=bugs)](https://sonarcloud.io/summary/new_code?id=CodeDesignPlus.Net.Generator)
[![Code Smells](https://sonarcloud.io/api/project_badges/measure?project=CodeDesignPlus.Net.Generator&metric=code_smells)](https://sonarcloud.io/summary/new_code?id=CodeDesignPlus.Net.Generator)
[![Coverage](https://sonarcloud.io/api/project_badges/measure?project=CodeDesignPlus.Net.Generator&metric=coverage)](https://sonarcloud.io/summary/new_code?id=CodeDesignPlus.Net.Generator)
[![Duplicated Lines (%)](https://sonarcloud.io/api/project_badges/measure?project=CodeDesignPlus.Net.Generator&metric=duplicated_lines_density)](https://sonarcloud.io/summary/new_code?id=CodeDesignPlus.Net.Generator)
[![Vulnerabilities](https://sonarcloud.io/api/project_badges/measure?project=CodeDesignPlus.Net.Generator&metric=vulnerabilities)](https://sonarcloud.io/summary/new_code?id=CodeDesignPlus.Net.Generator)


## Description
`CodeDesignPlus.Net.Generator` provides a powerful framework for generating code in .NET Core applications. This library simplifies the process of creating boilerplate code, enabling developers to increase productivity and maintain consistency across their projects.

## Table of Contents
- [About The Project](#about-the-project)
- [Installation](#installation)
- [Usage](#usage)
- [Roadmap](#roadmap)
- [Contributing](#contributing)
- [License](#license)
- [Contact](#contact)

## About The Project
`CodeDesignPlus.Net.Generator` provides a powerful framework for generating code in .NET Core applications. This library simplifies the process of creating boilerplate code, enabling developers to increase productivity and maintain consistency across their projects.

### Key Features
1. Code Generation: Automates the creation of repetitive boilerplate code (DTOs).
2. Consistency: Ensures uniform code structure and standards across projects.
3. Productivity: Increases developer efficiency by reducing manual coding efforts.
4. Integration: Seamlessly integrates with other CodeDesignPlus.Net libraries.
5. Scalability: Designed to handle scalable code generation needs.

## Installation
To install the package, run the following command:
```bash
dotnet add package CodeDesignPlus.Net.Generator
```

### Package layout
The package carries two assemblies:

- `analyzers/dotnet/cs/CodeDesignPlus.Net.Generator.dll`: the source generator. It depends on Roslyn and runs only inside the compiler; it never reaches the output of the application.
- `lib/netstandard2.0/CodeDesignPlus.Net.Generator.Attributes.dll`: the `[DtoGenerator]` attribute (namespace `CodeDesignPlus.Net.Generator.Attributes`). It has no dependencies, and it is the only assembly of the package that is copied to the output, so a library that reads the attribute at runtime (Mapster) loads it safely.

## Usage
For more information regarding the library, you can visit our documentation at [CodeDesignPlus Doc](https://doc.codedesignplus.com)

## Roadmap
Refer to [issues](https://github.com/codedesignplus/CodeDesignPlus.Net.Sdk/issues) for a list of proposed features and known issues.

## Roadmap
1. Fork the Project
2. Create your Feature Branch (git checkout -b features/AmazingFeature)
3. Commit your Changes (git commit -m 'Add some AmazingFeature')
4. Push to the Branch (git push origin feature/AmazingFeature)
5. Open a Pull Request

## License
Distributed under the MIT License. See LICENSE for more information.

## Contact
CodeDesignPlus - @CodeDesignPlus - wliscano@codedesignplus.com

Project Link: [CodeDesignPlus.Net.Generator](https://github.com/codedesignplus/CodeDesignPlus.Net.Sdk/tree/main/packages/CodeDesignPlus.Net.Generator)
