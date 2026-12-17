-- Migrate legacy hemou_meta.admin_document_types.fields JSON entries that stored
-- built-in validator keys in "validationRegex" before "validatorKey" was introduced.
UPDATE hemou_meta.admin_document_types AS dt
SET fields = migrated.new_fields
FROM (
    SELECT
        t.name,
        COALESCE(
            jsonb_agg(
                CASE
                    WHEN jsonb_typeof(e.elem) = 'object'
                     AND NOT (e.elem ? 'validatorKey')
                     AND jsonb_typeof(e.elem->'validationRegex') = 'string'
                     AND lower(e.elem->>'validationRegex') IN (
                         'none',
                         'non_empty',
                         'drawing_number',
                         'revision',
                         'date',
                         'scale',
                         'sheet',
                         'cert_number'
                     )
                    THEN (e.elem - 'validationRegex') || jsonb_build_object('validatorKey', e.elem->>'validationRegex')
                    ELSE e.elem
                END
                ORDER BY e.ord
            ),
            '[]'::jsonb
        ) AS new_fields
    FROM hemou_meta.admin_document_types AS t
    CROSS JOIN LATERAL jsonb_array_elements(t.fields) WITH ORDINALITY AS e(elem, ord)
    WHERE jsonb_typeof(t.fields) = 'array'
    GROUP BY t.name
) AS migrated
WHERE dt.name = migrated.name
  AND dt.fields IS DISTINCT FROM migrated.new_fields;
