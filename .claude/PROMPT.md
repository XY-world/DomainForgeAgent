# Default Prompt Template

When processing tasks, DomainForgeAgent will use this template if no custom template is specified in the repository.

## Task: {{TITLE}}

DevOps Work Item: #{{DEVOPS_ID}}

## Requirements

{{REQUIREMENTS}}

## Instructions

1. **Analyze** the existing codebase structure and conventions
2. **Plan** the implementation approach
3. **Implement** the required changes following project standards
4. **Test** by writing and running appropriate unit tests
5. **Document** any new public APIs or significant changes

## Constraints

- Follow existing code style and patterns
- Maintain backward compatibility where applicable
- Add appropriate error handling and logging
- Include inline documentation for complex logic
- Ensure all existing tests continue to pass

## Output

After implementation:
- All new/modified files should be saved
- Unit tests should pass
- Code should be ready for review
