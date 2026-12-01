// Only this adapter and the pinned NIH distribution execute inside the session.
(() => {
    const utils = ucumPkg.UcumLhcUtils.getInstance();
    // Catalog entries and computed units share the prototype of the pinned metre entry.
    const unitPrototype = Object.getPrototypeOf(utils.getSpecifiedUnit("m", "validate", false).unit);
    const pairs = [];

    function resolve(code) {
        const result = utils.getSpecifiedUnit(code, "validate", false);
        const unit = result.unit;
        return result.status === "valid" && result.origString === code && unit !== null &&
            typeof unit === "object" && Object.getPrototypeOf(unit) === unitPrototype ? unit : null;
    }

    function supported(code, unit) {
        return !unit.isArbitrary_ && (unit.cnv_ == null ||
            (code === "Cel" && unit.cnv_ === "Cel") ||
            (code === "[degF]" && unit.cnv_ === "degF"));
    }

    function compile(source, target) {
        const from = resolve(source);
        if (!from) return ["InvalidCode", "Source"];
        const to = resolve(target);
        if (!to) return ["InvalidCode", "Target"];
        if (!supported(source, from)) return ["UnsupportedUnit", "Source"];
        if (!supported(target, to)) return ["UnsupportedUnit", "Target"];
        const family = utils.detectConversionType(from, to);
        if (family !== "normal") {
            let compatible;
            switch (family) {
                case "mol|mass": compatible = from.isMolMassCommensurable(to); break;
                case "eq|mass": compatible = from.isEqMassCommensurable(to); break;
                case "eq|mol": compatible = from.isEqMolCommensurable(to); break;
                case "eq|mol|mass": compatible = from.isEqMolMassCommensurable(to); break;
                default: throw new Error("Unknown conversion family");
            }
            return [compatible ? "ContextRequired" : "Incommensurable"];
        }
        if ((from.dim_ && to.dim_ && !from.dim_.equals(to.dim_)) ||
            (!!from.dim_ !== !!to.dim_) ||
            (from.dim_ && to.dim_ && (from.dim_.isNull() || to.dim_.isNull()))) {
            return ["Incommensurable"];
        }
        const id = pairs.length;
        pairs.push({from, to});
        return id;
    }

    function convert(id, values) {
        const pair = pairs[id];
        for (let i = 0; i < values.length; ++i) {
            const result = pair.to.convertFrom(values[i], pair.from);
            if (!Number.isFinite(result)) return i;
            values[i] = result === 0 ? 0 : result;
        }
        return values;
    }

    return {compile, convert};
})();
