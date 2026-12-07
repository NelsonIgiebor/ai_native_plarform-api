
global using System.ComponentModel.DataAnnotations.Schema;
global using System.ComponentModel.DataAnnotations;
global using System.Text.Json.Serialization;
global using Microsoft.EntityFrameworkCore.Metadata.Builders; 
global using System.Reflection;

global using Microsoft.AspNetCore.Http.Features;
global using System.Text.Json;
global using Asp.Versioning.Builder;
global using Asp.Versioning;
 
global using System.Net.Http.Json;

global using Microsoft.EntityFrameworkCore;

global using Microsoft.EntityFrameworkCore.Design;

global using EntityFrameworkCore.AutoHistory;
global using EntityFrameworkCore.AutoHistory.Extensions;

global using System.Security.Claims;
global using System.IdentityModel.Tokens.Jwt;

global using Npgsql;

global using System.Security.Cryptography;
global using System.Text.Json.Nodes;
global using System.Text.RegularExpressions;

global using Scalar.AspNetCore;
global using Microsoft.AspNetCore.Authentication.JwtBearer;
global using Microsoft.IdentityModel.Tokens;
global using System.Text;
global using System.Threading.RateLimiting;

global using UppaFederation.GlobalEnums;
global using Microsoft.EntityFrameworkCore.Diagnostics;
global using Microsoft.AspNetCore.Http.Connections;
global using Hangfire;

global using UppaFederation.EncryptEFCoreColumn;
global using UppaFederation.Shared;
global using UppaFederation.Shared.EndPoints;
global using UppaFederation.Messaging;

global using UppaFederation.Builders.Hubs;
global using UppaFederation.Builders.Services;
global using UppaFederation.Shared.TemplateCatalog;

global using UppaFederation.Logger; 
global using UppaFederation.Builders.Contracts;

global using UppaFederation.Builders.Endpoints; 
 
global using UppaFederation.Builders.Data;
global using UppaFederation.Builders.Data.Domain;
global using UppaFederation.Builders.Plugins;
global using UppaFederation.Builders.Data.Enums;
global using Polly;

global using UppaFederation.Builders.Data.Entities;
global using UppaFederation.Builders.Data.Entities.Hr;
global using UppaFederation.BusinessVocabulary.Contracts;
