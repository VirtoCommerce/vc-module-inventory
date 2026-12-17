# Virto Commerce Inventory Module

[![CI status](https://github.com/VirtoCommerce/vc-module-inventory/workflows/Module%20CI/badge.svg?branch=dev)](https://github.com/VirtoCommerce/vc-module-inventory/actions?query=workflow%3A"Module+CI") [![Quality gate](https://sonarcloud.io/api/project_badges/measure?project=VirtoCommerce_vc-module-inventory&metric=alert_status&branch=dev)](https://sonarcloud.io/dashboard?id=VirtoCommerce_vc-module-inventory) [![Reliability rating](https://sonarcloud.io/api/project_badges/measure?project=VirtoCommerce_vc-module-inventory&metric=reliability_rating&branch=dev)](https://sonarcloud.io/dashboard?id=VirtoCommerce_vc-module-inventory) [![Security rating](https://sonarcloud.io/api/project_badges/measure?project=VirtoCommerce_vc-module-inventory&metric=security_rating&branch=dev)](https://sonarcloud.io/dashboard?id=VirtoCommerce_vc-module-inventory) [![Sqale rating](https://sonarcloud.io/api/project_badges/measure?project=VirtoCommerce_vc-module-inventory&metric=sqale_rating&branch=dev)](https://sonarcloud.io/dashboard?id=VirtoCommerce_vc-module-inventory)

The Inventory module represents a store inventory management system. The main goal of the Inventory module is to control inventory levels and manage fulfillment centers.

Inventory is often a company's largest current asset, which means it must be monitored accurately. Inventory is counted and valued at the end of each accounting period to determine the company's profits or losses.

In the e-commerce sector, a day-to-day management of inventory helps increase business intelligence and visibility. Ecommerce business owners have better ongoing control when they have constant eyes on inventory.


## Key features

* Inventory tracking
* Stock level controlling
* Fulfillment center management
* Preoder and backorder functions included
* Easily customized

## AI agents (MCP)

With the [MCP module](https://github.com/VirtoCommerce/vc-module-mcp) installed, Inventory adds two tools to the back-office MCP endpoint, `/admin/mcp`, and its parts to the setups of the Store and Catalog modules' toolsets: `inventory` to a store's setup and `stock` to a product's.

| Tool | What it does | Permission |
| --- | --- | --- |
| `list_fulfillment_centers` | The fulfillment centers with their addresses, and the stores that sell from each | `inventory:fulfillment:read` |
| `set_up_fulfillment_center` | Creates a fulfillment center or changes one, and links it to a store | `inventory:fulfillment:edit`; linking also needs `store:update` |

Without the MCP module, Inventory adds no tools and no permissions to any role; its parts still serve the stores' and products' setups.

### The catalog manager's role

Inventory adds these permissions to the Catalog module's **Catalog manager (AI agents)** role (`InventoryRolePermissions`), which the MCP module's **Agent setup** screen creates:

```json
["inventory:access", "inventory:fulfillment:read", "inventory:fulfillment:edit"]
```

`inventory:access` opens the Inventory screens in the back office, and the two others open the tools above; linking a center to a store also needs `store:update`, which the catalog manager's role does not hold. The `stock` part adds `inventory:read` and `inventory:update` to the same role itself, and the `inventory` part adds `inventory:fulfillment:read` to the Store module's store administrator role.

## Documentation

* [Inventory module user documentation](https://docs.virtocommerce.org/platform/user-guide/inventory/overview/)
* [REST API](https://virtostart-demo-admin.govirto.com/docs/index.html?urls.primaryName=VirtoCommerce.Inventory)
* [View on GitHub](https://github.com/VirtoCommerce/vc-module-inventory)

### Available resources

* Module related service implementations as a <a href="https://www.nuget.org/packages/VirtoCommerce.InventoryModule.Data" target="_blank">NuGet package</a>
* API client as a <a href="https://www.nuget.org/packages/VirtoCommerce.InventoryModule.Client" target="_blank">NuGet package</a>

## References

* [Deployment](https://docs.virtocommerce.org/platform/developer-guide/Tutorials-and-How-tos/Tutorials/deploy-module-from-source-code/)
* [Installation](https://docs.virtocommerce.org/platform/user-guide/modules-installation/)
* [Home](https://virtocommerce.com)
* [Community](https://www.virtocommerce.org)
* [Download latest release](https://github.com/VirtoCommerce/vc-module-inventory/releases/latest)

### License

Copyright (c) Virtosoftware Ltd.  All rights reserved.

Licensed under the Virto Commerce Open Software License (the "License"); you
may not use this file except in compliance with the License. You may
obtain a copy of the License at

http://virtocommerce.com/opensourcelicense

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or
implied.
