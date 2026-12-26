# Documentation conventions

Moved here from `CLAUDE.md` on 2026-11-06 (issue-driven workflow, ADR-013) so it is only loaded when a task actually writes into `Documentation/` or touches `persona.md`, instead of on every agent session. Content is unchanged apart from the note directly below.

> **Note (2026-11-06):** new implementation work is planned and tracked in **GitHub issues** — the five stages below are driven by Timothy's `@claude` comments, and the agent mirrors the current stage in a `stage-*` label (see `docs/AI_WORKFLOW.md`). Plans 001–005 in `Documentation/ImplementationPlans/` stay as the historic record. Brainstorms, Learning lectures and SkillGapAnalysis documents continue exactly as described here.

## Rules 
- When you generate a markdown file, it should be in the format of (number of sequence in folder)-(Title). This way it is easy to organize the documents in time sequenced order. To keep the ordering, the (number of sequence in folder) should be three digits (eg, 001, 002, 003, ..., 035, etc). Then in the document, you should have the first line telling the time of creation in the format of Year_Month_Day_Hour_Min-(Title), where min hour day month year are all numbers so the organization is easy.
- Also feel free to update my persona.md file when you find new information about me which you think will be helpful to capture. My persona.md is a living document which keeps a wholistic idea of who I am, my current state, my goals, and the projects which I have worked on (and the skills which those projects demonstraite). I use this persona.md file in many projects, including one which gives the agent an understanding of my situation, so we can think of ideas for projects and other things I need to do to accomplish my goals (learning, building tools I use, and sharing what I build). You can edit this persona.md file at any time if you see that a change would be helpful, regardless of if the user explicitly asks in their prompt.

## Documentation Folders
### Brainstorms
Documents in this folder are for coming up with creative new ideas and outlining general directions and possibilities which might be able to be taken with this project. Things in this folder are speculitive in nature.

### Learning
Documents in this folder should be in the form of a lecture. Your job is to go though my project and identify any gaps in my knowledge. You can find gaps by looking at my comments which tell what I was thinking at the time, by looking to see if I made mistakes, to see if I am implementing things in a suboptimal way, etc

Based on your analysis, create a full markdown file in the form of a lecture which teaches all of the concepts which you feel I am missing. The document can include diagrams and anything else you feel would be helpful in the goal of helping me fully understand the concepts.

### SkillGapAnalysis
Documents in this folder are for archive purposes. I will use documents in here to be able to keep track over time of gaps which have been found in myself, and be able to come up with mitigation plans.

### ProjectCaptures

This folder will contain one single file which are used to capture the state of the project at the time requested. This document should only be appended onto by logging a new state. Don't append to this document unless the user specificlly asks for it. When the user ask to add documents to all folders in documentation, they do not mean this one unless specificlly said to do this targeted file. This document should be mainly for concuption of other llm models. The point of this file is to be able to capture and articulate the state of the project, design difficulties I am having, and highlight what is worth sharing about it. I will copy and paste this file into my other projects to help me track the projects I am doing. (It was first written for interview preparation; that is no longer the goal, so earlier captures read that way.)

### ImplementationPlans

Documents in this folder will be for implementation plans which the AI will create for themselves to be able to reviewed by Timothy, and then with permission from Timothy followed though step by step. 

These documents will have multiple stages. Within each stage, a dynamic conversation will take place. The way it will work is that each markdown will appended in a chronological order. There will be a discussion between Timothy and the AI to communicate between each other and come to an eventually conclusion. Then the next stage will begin.

#### Stage 1 (Design Documentation)

Timothy outlines the goals for this implementation plan. 

#### Stage 2 (Discussion)

Stage 2 will be a dynamic conversation between Timothy and the AI agent. Discussions will take place in describing the feature desired to be implemented, potential issues, technical difficulties, architecture designs and considerations, and anything else which should be discussed.

#### Stage 3 (Implementation Planning)

Stage 3 will be where the AI takes the conversation and direction described in Stage 2, and creates a full detailed implementation plan. This will be a step by step explanation as to what the AI is planning on doing, how it plans to accomplish it, and everything broken down into sub-steps. This way when we eventually reach stage 4, it will be easy for Timothy to give permission for steps at a time and verify.

##### Stage 3 Discussion Subsection

This subsection will be where the dynamic conversation takes place. This will be another chronological discussion where Timothy and the AI discuss the Implementation Plan developed by the AI. 

As this conversation goes back and forth, the AI will make changes to the Implementation Plan. (Notice that this means that the implementation plan will be dynamic and not a chronological timeline.)

#### Stage 4 (Implementation)

Stage 4 will begin once Stage 3 has been agreed upon. This stage will consist of Timothy giving step by step permissions for the ai to implement each of the steps which it had outlined in the Stage 3. 

This will also be a chronological discussion where the AI gives a summary for each of the steps which it attempted to do. The things which were changed, any problems or unexpected issues which arose, and the state of the system at at this point.

#### Stage 5 (Final Results, Testing, Verficiation)

Once the implementation has been fully finished, it needs to be tested and verified. This stage will be the location for verification documentation.

### ImplementationPlans (Release Plan)

This document will follow the same workflow as the normal 'Implementation Plan' but the structure of the document and the purpose will be completely different. This documents purpose is to get the project ready for release.

This will be a markdown file in the same location as the other Implementation Plans and follow the same number incrementing rule, but the title will be Release-X.0 

#### Release Checklist

Create a checklist of all items which need to be done, tested, verified, understood ect.

This is also where the clean up and polish tasks can be done to ensure that the product is ready for release.

#### Packaging Plan

The project needs to be able to be packaged after its release. We need to come up with a strategy as to how we can release this product to the public. The point of this is to actually deploy it.

#### Presentation

Because I make YouTube vidoes, I want to do a video where I showcase the project and give a demonstration. I will then share the video with people who might use or learn from the project. In this section, outline the entirety of what I should cover and discuss in the video.