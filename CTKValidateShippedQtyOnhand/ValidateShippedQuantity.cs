using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using System;

namespace CTKValidateShippedQtyOnhand
{
    public class ValidateShippedQuantity : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            var factory = (IOrganizationServiceFactory)serviceProvider.GetService(typeof(IOrganizationServiceFactory));
            var service = factory.CreateOrganizationService(context.UserId);
            var tracing = (ITracingService)serviceProvider.GetService(typeof(ITracingService));

            try
            {
                // Validate target
                if (!(context.InputParameters.Contains("Target") && context.InputParameters["Target"] is Entity target))
                    return;

                if (!string.Equals(context.PrimaryEntityName, "ctkyelo_materialrequestlinedelivery", StringComparison.OrdinalIgnoreCase))
                    return;

                // 🔥 Only trigger when status is being updated
                if (!target.Contains("ctkyelo_linestatusreason"))
                    return;

                var status = target.GetAttributeValue<OptionSetValue>("ctkyelo_linestatusreason")?.Value;

                int SHIPPED = 573850001; // ✔️ Your shipped value

                if (status != SHIPPED)
                    return;

                // ===============================
                // 🔥 Get full record (safe retrieve)
                // ===============================
                var full = service.Retrieve(
                    "ctkyelo_materialrequestlinedelivery",
                    target.Id,
                    new ColumnSet("ctkyelo_product", "ctkyelo_fromwarehouse", "ctkyelo_requestedquantity")
                );

                var product = full.GetAttributeValue<EntityReference>("ctkyelo_product");
                var warehouse = full.GetAttributeValue<EntityReference>("ctkyelo_fromwarehouse");

                // ===============================
                // 🔥 Safe shipped qty casting
                // ===============================
                decimal shippedQty = 0;

                if (full.Contains("ctkyelo_requestedquantity"))
                {
                    var val = full["ctkyelo_requestedquantity"];

                    if (val is decimal d) shippedQty = d;
                    else if (val is double db) shippedQty = Convert.ToDecimal(db);
                    else if (val is int i) shippedQty = i;
                }

                if (product == null || warehouse == null)
                {
                    throw new InvalidPluginExecutionException(
                        "Product and Warehouse must be specified before completing shipment."
                    );
                }

                // ===============================
                // 🔍 Get On-Hand (Field Service)
                // ===============================
                var query = new QueryExpression("msdyn_productinventory")
                {
                    ColumnSet = new ColumnSet("msdyn_qtyonhand"),
                    TopCount = 1
                };

                query.Criteria.AddCondition("msdyn_product", ConditionOperator.Equal, product.Id);
                query.Criteria.AddCondition("msdyn_warehouse", ConditionOperator.Equal, warehouse.Id);

                var result = service.RetrieveMultiple(query);

                if (result.Entities.Count == 0)
                {
                    throw new InvalidPluginExecutionException(
                        "No available inventory found for the selected product and warehouse."
                    );
                }

                var entity = result.Entities[0];

                // ===============================
                // 🔥 Safe On-Hand casting (IMPORTANT FIX)
                // ===============================
                double onHandDouble = entity.GetAttributeValue<double?>("msdyn_qtyonhand") ?? 0;
                decimal onHandQty = Convert.ToDecimal(onHandDouble);

                // ===============================
                // 🚫 Validation
                // ===============================
                if (shippedQty > onHandQty)
                {
                    throw new InvalidPluginExecutionException(
                        $"Shipped quantity ({Convert.ToInt32(shippedQty)}) exceeds available on-hand quantity ({Convert.ToInt32(onHandQty)}). Please adjust the quantity."
                    );
                }
            }
            catch (InvalidPluginExecutionException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidPluginExecutionException("Error validating shipped quantity: " + ex.Message);
            }
        }
    }
}