global using System;
global using System.Collections.Generic;
global using System.ComponentModel.DataAnnotations;
global using System.Diagnostics.Tracing;
global using System.Threading;
global using System.Threading.Tasks;

global using Azure.Messaging.ServiceBus;
global using Azure.Messaging.ServiceBus.Administration;

global using Microsoft.Extensions.Logging;

global using CodeDesignPlus.Net.Core.Abstractions;
global using CodeDesignPlus.Net.PubSub.Abstractions;
global using CodeDesignPlus.Net.PubSub.Abstractions.Options;
global using CodeDesignPlus.Net.Core.Abstractions.Outbox;
